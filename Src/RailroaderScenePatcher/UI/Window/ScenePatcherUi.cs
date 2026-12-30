// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Families;
using RailroaderScenePatcher.Core.Runtime;
using RailroaderScenePatcher.Core.Scene;
using RailroaderScenePatcher.Session;
using TMPro;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class ProblemButtonText : MonoBehaviour
{
    internal (RectTransform Frame, TMP_Text Text, string Label)? shown;
    float lastWidth;

    void LateUpdate()
    {
        if (shown is not { } set)
            return;
        var width = set.Frame.rect.width;
        if (width <= 0 || width == lastWidth)
            return;
        lastWidth = width;
        set.Text.text = ScenePatcherUi.ProblemButtonLabel(set.Label, width, value =>
            set.Text.GetPreferredValues(value).x
        );
    }
}

internal sealed class ListHeading(string text) : TMP_Dropdown.OptionData("— " + text + " —");

internal sealed class ListHeadingRows : MonoBehaviour
{
    void Start()
    {
        var dropdown = GetComponentInParent<TMP_Dropdown>();
        var rows = GetComponentsInChildren<Toggle>();
        Toggle? above = null;
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (dropdown.options[i] is ListHeading)
            {
                row.transition = Selectable.Transition.None;
                row.interactable = false;
                var text = row.GetComponentInChildren<TMP_Text>();
                text.fontStyle |= FontStyles.Bold;
                text.color = dropdown.captionText.color;
                continue;
            }
            if (above != null)
            {
                var (down, up) = (above.navigation, row.navigation);
                down.selectOnDown = down.selectOnRight = row;
                up.selectOnUp = up.selectOnLeft = above;
                (above.navigation, row.navigation) = (down, up);
            }
            above = row;
        }
    }
}

internal struct UiAct
{
    internal string Label;
    internal string? Tip,
        Reason,
        Title,
        Other;
    internal Action Run;
    internal Func<string?>? Live;
}

internal struct TrackLocationRow
{
    internal UiAct Set,
        Detach,
        Clear,
        Pick;

    internal TrackLocationRow(UiAct set, UiAct detach, UiAct clear, UiAct pick)
    {
        Set = set;
        Detach = detach;
        Clear = clear;
        Pick = pick;
    }
}

internal sealed class ScenePatcherUi
{
    internal static string TabId(InspectorTab tab) =>
        tab switch
        {
            InspectorTab.Object => "object",
            InspectorTab.Connections => "connections",
            InspectorTab.Details => "details",
            _ => throw new ArgumentOutOfRangeException(nameof(tab)),
        };

    internal static InspectorTab TabOf(string? id) =>
        id switch
        {
            "connections" => InspectorTab.Connections,
            "details" => InspectorTab.Details,
            _ => InspectorTab.Object,
        };

    internal const float InspectorMinimumWidth = 350,
        TabBodyMinimumHeight = 100,
        RowHeight = 24,
        ChoiceHeight = 26,
        ChoiceCaptionWidth = 74,
        LineHeight = 20,
        TabStripHeight = 30,
        InspectorMessageHeight = 124,
        FilePanelMessageHeight = 84,
        LampRaise = 4,
        LampDot = 10;
    internal const float MessageAreaMaximumScale = 2f;
    internal const string Red = "#FF8080",
        Amber = "#E8A33D",
        Green = "#7FB86B",
        Blue = "#4DCCFF";
    internal const float ButtonPadding = 6,
        ActionRowBudget = 340,
        ActionRowSpacing = 4;

    internal static string ProblemButtonLabel(string label, float buttonWidth, Func<string, float> measure)
    {
        var width = buttonWidth - 2 * ButtonPadding;
        if (measure(label) <= width)
            return label;
        label = ShortLabel(label);
        if (measure(label) <= width)
            return label;
        var starts = StringInfo.ParseCombiningCharacters(label);
        for (var i = starts.Length - 1; i >= 0; i--)
        {
            var candidate = label.Substring(0, starts[i]).TrimEnd() + "…";
            if (measure(candidate) <= width)
                return candidate;
        }
        return String.Empty;
    }

    internal static float ButtonWidth(params float[]? labelWidths)
    {
        float widest = 0;
        foreach (var width in labelWidths ?? Array.Empty<float>())
            if (width > widest)
                widest = width;
        return (float)Math.Ceiling(widest + 2 * ButtonPadding);
    }

    internal static bool RowFits(IReadOnlyCollection<float> widths) =>
        widths.Aggregate(0f, (total, width) => total + width) + Math.Max(0, widths.Count - 1) * ActionRowSpacing
        <= ActionRowBudget;

    internal static string ShortLabel(string label) =>
        label switch
        {
            InspectorLayout.RemoveModification => "Remove",
            FilePanelState.Copy => "Copy",
            ReplacementMarkerIdState.RepairDuplicateId => "Repair ID",
            _ => label,
        };

    static readonly Regex AxisValue = new Regex(@"\b[XYZ] [^\s<>]+(?: \((?:m|deg)\))?");
    static readonly Regex PathToken = new Regex(@"(?<!<)[^\s<>""']*[\\/][^\s<>""']+");
    static Sprite? lampSprite;

    readonly Func<NativePresentation?> presentation;
    readonly Func<SceneObservation?> selectedRow;
    readonly Func<bool> inventoryStale;
    readonly ITrackBindingScene trackBindings;
    readonly (
        string[] Placement,
        string[] Binding,
        Action BindingChanged,
        Action<int, TMP_InputField> BindPlacementInput,
        Action<int, TMP_InputField> BindInput,
        Action<TMP_InputField> BeginNumericEdit
    ) edits;
    readonly List<Action> typed = new List<Action>();

    internal ScenePatcherUi(
        Func<NativePresentation?> presentation,
        Func<SceneObservation?> selected,
        Func<bool> inventoryStale,
        ITrackBindingScene trackBindings,
        (
            string[] Placement,
            string[] Binding,
            Action BindingChanged,
            Action<int, TMP_InputField> BindPlacementInput,
            Action<int, TMP_InputField> BindInput,
            Action<TMP_InputField> BeginNumericEdit
        ) edits
    )
    {
        this.presentation = presentation;
        selectedRow = selected;
        this.inventoryStale = inventoryStale;
        this.trackBindings = trackBindings;
        this.edits = edits;
    }

    internal NativePresentation? Presentation => presentation();
    internal NativePresentation LivePresentation =>
        presentation() ?? throw new InvalidOperationException("The patcher window has no presentation.");

    internal void ClearTyped() => typed.Clear();

    internal void AddTyped(Action update) => typed.Add(update);

    internal void FieldsChanged()
    {
        foreach (var update in typed.ToArray())
        {
            try
            {
                update();
            }
            catch { }
        }
    }

    internal static UiAct Slot(
        string label,
        string? tip,
        string? reason,
        Action run,
        string? title = null,
        string? other = null
    ) =>
        new UiAct
        {
            Label = label,
            Tip = tip,
            Reason = reason,
            Run = run,
            Title = title,
            Other = other,
        };

    internal static UiAct Typed(UiAct act, Func<string?> live)
    {
        act.Live = live;
        act.Reason = live();
        return act;
    }

    internal static string Literal(string? value)
    {
        var markup = (value ?? "").Replace("<", "<noparse><</noparse>");
        return markup.Contains("  ") ? AxisValue.Replace(markup, "<nobr>$0</nobr>") : markup;
    }

    internal static string Tint(string color, string value) => "<color=" + color + ">" + Literal(value) + "</color>";

    internal static string Breakable(string? path) => (path ?? "").Replace("/", "/\u200B");

    internal static string PathBreaks(string markup) => PathToken.Replace(markup ?? "", match =>
        {
            var parts = Regex.Split(match.Value, @"([\\/])");
            var result = new System.Text.StringBuilder();
            foreach (var part in parts)
            {
                if (part == "\\" || part == "/")
                    result.Append(part).Append('\u200B');
                else if (part.Length != 0)
                    result.Append("<nobr>").Append(part).Append("</nobr>");
            }
            return result.ToString();
        });

    internal static void FreeText(TMP_InputField field)
    {
        field.contentType = TMP_InputField.ContentType.Standard;
        field.characterValidation = TMP_InputField.CharacterValidation.None;
        field.inputValidator = null;
        field.onValidateInput = null;
    }

    internal static void AlignNumeric(RectTransform input)
    {
        var field = input.GetComponent<TMP_InputField>();
        var text = field == null ? null : field.textComponent;
        if (text != null)
            text.alignment = TextAlignmentOptions.Right;
    }

    internal static void AllowDuringRepair(RectTransform rect)
    {
        rect.Ensure<CanvasGroup>().ignoreParentGroups = true;
    }

    internal IConfigurableElement Button(UIPanelBuilder builder, string label, Action action)
    {
        var button = builder.AddButtonCompact(label, LivePresentation.Action(action));
        foreach (var text in button.RectTransform.GetComponentsInChildren<TMP_Text>(true))
            text.richText = false;
        return button;
    }

    internal RectTransform Dropdown(
        UIPanelBuilder builder,
        IEnumerable<string> labels,
        int current,
        string title,
        string tip,
        string? block,
        Action<int> choose
    ) => Dropdown(builder, RowsOf(labels), current, title, tip, block, choose);

    static List<TMP_Dropdown.OptionData> RowsOf(IEnumerable<string> labels) =>
        labels.Select(label => new TMP_Dropdown.OptionData(label)).ToList();

    RectTransform Dropdown(
        UIPanelBuilder builder,
        List<TMP_Dropdown.OptionData> rows,
        int current,
        string title,
        string tip,
        string? block,
        Action<int> choose
    )
    {
        var picker = builder.AddDropdown(rows.Select(row => row.text).ToList(), current, index =>
        {
            if (index != current)
                LivePresentation.Action(() => choose(index))();
        });
        var dropdown = picker.GetComponent<TMP_Dropdown>();
        picker.Tooltip(() =>
            dropdown.IsExpanded ? TooltipInfo.Empty : new TooltipInfo(title, EditReasons.Tooltip(tip, block))
        );
        dropdown.interactable = block == null;
        var (shown, item) = (dropdown.captionText, dropdown.itemText);
        shown.richText = item.richText = false;
        item.enableAutoSizing = false;
        item.fontSize = shown.fontSizeMin;
        item.overflowMode = shown.overflowMode;
        dropdown.options = rows;
        if (rows.Any(row => row is ListHeading))
            dropdown.template.gameObject.AddComponent<ListHeadingRows>();
        dropdown.onValueChanged.AddListener(_ => dropdown.SetValueWithoutNotify(current));
        return picker;
    }

    internal void Choice(
        UIPanelBuilder builder,
        string caption,
        string tip,
        IEnumerable<string> options,
        int chosen,
        string? block,
        Action<int> choose,
        UiAct? beside = null,
        string? unchosen = null
    ) => Choice(builder, caption, tip, RowsOf(options), chosen, block, choose, beside, unchosen);

    internal void Choice(
        UIPanelBuilder builder,
        string caption,
        string tip,
        List<TMP_Dropdown.OptionData> rows,
        int chosen,
        string? block,
        Action<int> choose,
        UiAct? beside = null,
        string? unchosen = null
    ) =>
        HRow(
            builder,
            row =>
            {
                FieldLabel(row, caption).Width(ChoiceCaptionWidth);
                var picker = Dropdown(row, rows, chosen, caption, tip, block, choose)
                    .Height(ChoiceHeight)
                    .EqualFlexibleWidth(0);
                if (chosen < 0)
                {
                    var dropdown = picker.GetComponent<TMP_Dropdown>();
                    var hint = UnityEngine.Object.Instantiate(dropdown.captionText, picker);
                    hint.text = unchosen;
                    dropdown.placeholder = hint;
                    dropdown.SetValueWithoutNotify(chosen);
                }
                if (beside is { } act)
                    ActButton(row, act);
            },
            ChoiceHeight
        );

    internal static void PlainLabel(UIPanelBuilder builder, string value) => builder.AddLabel(Literal(value));

    internal static RectTransform FieldLabel(UIPanelBuilder builder, string label) =>
        builder.AddLabel("<style=FieldLabel>" + Literal(label) + "</style>");

    internal static RectTransform Field(UIPanelBuilder builder, string label, string? value) =>
        FieldMarkup(builder, label, Literal(value));

    internal static RectTransform FieldMarkup(UIPanelBuilder builder, string label, string markup)
    {
        FieldLabel(builder, label);
        return builder.AddLabel(markup);
    }

    internal static RectTransform Section(UIPanelBuilder builder, string title, bool divider = true)
    {
        if (divider)
            builder.AddHRule();
        return builder.AddLabel("<b>" + Literal(title) + "</b>");
    }

    internal static RectTransform Heading(
        UIPanelBuilder builder,
        string markup,
        string? title,
        string? full,
        bool wrap = false
    )
    {
        var line = builder
            .AddLabel("<style=H3>" + markup + "</style>")
            .TextWrap(
                wrap ? TextOverflowModes.Overflow : TextOverflowModes.Ellipsis,
                wrap ? TextWrappingModes.Normal : TextWrappingModes.NoWrap
            );
        if (!String.IsNullOrEmpty(full))
            line.Tooltip(title, full);
        return line;
    }

    internal static RectTransform Line(
        UIPanelBuilder builder,
        string markup,
        string? title,
        string? full,
        float height = LineHeight
    )
    {
        var line = builder
            .AddLabel(markup)
            .TextWrap(TextOverflowModes.Ellipsis, TextWrappingModes.NoWrap)
            .Height(height);
        if (!String.IsNullOrEmpty(full))
            line.Tooltip(title, full);
        return line;
    }

    internal static RectTransform FittedLine(
        UIPanelBuilder builder,
        string markup,
        string? title,
        string? full,
        float height = LineHeight
    )
    {
        var line = builder
            .AddLabel(markup)
            .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.NoWrap)
            .Height(height);
        if (!String.IsNullOrEmpty(full))
            line.Tooltip(title, full);
        var text = line.GetComponent<TMP_Text>();
        if (text == null)
            text = line.GetComponentInChildren<TMP_Text>(true);
        if (text == null)
            return line;
        var fitter = line.GetComponent<ContentSizeFitter>();
        if (fitter != null)
            fitter.enabled = false;
        var width = Mathf.Ceil(text.GetPreferredValues(markup).x) + 1f;
        var layout = line.Ensure<LayoutElement>();
        layout.minWidth = width;
        layout.preferredWidth = width;
        layout.flexibleWidth = 0;
        return line;
    }

    internal static RectTransform WrappedLine(UIPanelBuilder builder, string markup) =>
        builder.AddLabel(markup).TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);

    internal static RectTransform Toggle(
        UIPanelBuilder builder,
        string label,
        string tip,
        string? block,
        Func<bool> read,
        Action<bool> set
    )
    {
        var toggle = builder
            .HStack(row =>
            {
                row.AddToggle(read, set, block == null);
                row.AddLabel(label);
            })
            .Height(RowHeight);
        if (block != null)
            foreach (var text in toggle.GetComponentsInChildren<TMP_Text>(true))
                text.alpha = InactiveStyle.Alpha;
        toggle.Tooltip(label, EditReasons.Tooltip(tip, block));
        return toggle;
    }

    internal static RectTransform HRow(
        UIPanelBuilder builder,
        Action<UIPanelBuilder> build,
        float height = RowHeight,
        float spacing = 4f,
        bool spacer = false
    )
    {
        var rect = builder.HStack(row =>
        {
            row.ConfigureLayout(spacing);
            build(row);
            if (spacer)
                row.Spacer();
        });
        rect.ChildrenKeepHeight().Height(height);
        return rect;
    }

    internal void TwoSegmentSwitch(
        UIPanelBuilder builder,
        string firstLabel,
        bool firstActive,
        Action firstClick,
        string? firstTip,
        string secondLabel,
        bool secondActive,
        Action secondClick,
        string? secondTip
    )
    {
        builder.AddSegmentedControlCompact(
            segments =>
            {
                var a = segments.AddSegment(firstLabel, firstActive, LivePresentation.Action(firstClick));
                if (firstTip != null)
                    a.Tooltip(firstLabel, firstTip);
                var b = segments.AddSegment(secondLabel, secondActive, LivePresentation.Action(secondClick));
                if (secondTip != null)
                    b.Tooltip(secondLabel, secondTip);
            },
            false
        );
    }

    internal RectTransform ScrollBody(
        UIPanelBuilder builder,
        float minHeight,
        Action<UIPanelBuilder> body,
        float? preferredHeight = null,
        float flexibleHeight = 10000,
        bool addMask = true,
        bool keepPosition = true
    )
    {
        var view = LivePresentation.Scroll(
            builder,
            minHeight,
            content =>
            {
                content.ConfigureLayout(4f);
                body(content);
            },
            keepPosition
        );
        var fill = view.GetComponent<LayoutElement>();
        if (fill != null)
        {
            fill.minHeight = minHeight;
            fill.preferredHeight = preferredHeight ?? minHeight;
            fill.flexibleHeight = flexibleHeight;
        }
        if (addMask)
            EnsureViewportMask(view.GetComponent<ScrollRect>().viewport);
        return view;
    }

    internal static void EnsureViewportMask(RectTransform viewport)
    {
        if (viewport != null && viewport.GetComponent<RectMask2D>() == null && viewport.GetComponent<Mask>() == null)
            viewport.gameObject.AddComponent<RectMask2D>();
    }

    internal void DisclosureSection(
        UIPanelBuilder builder,
        string title,
        bool longForm,
        Action toggle,
        bool divider = true,
        string? toggleTip = null
    )
    {
        if (divider)
            builder.AddHRule();
        builder
            .HStack(row =>
            {
                var heading = row.AddLabel("<b>" + Literal(title) + "</b>");
                heading.Ensure<LayoutElement>().flexibleWidth = 0;
                foreach (var text in heading.GetComponentsInChildren<TMP_Text>(true))
                    text.textWrappingMode = TextWrappingModes.NoWrap;
                var headingText = heading.GetComponentInChildren<TMP_Text>(true);
                LivePresentation.DisclosureTriangle(
                    heading.parent,
                    longForm,
                    headingText != null ? headingText.color : Color.white,
                    toggle,
                    heading,
                    new TooltipInfo(
                        title,
                        toggleTip ?? (longForm ? "Show short relative paths." : "Show full scene paths.")
                    )
                );
                row.Spacer();
            })
            .Height(NativePresentation.DisclosureHitSize);
    }

    internal static void StarterPositionNote(UIPanelBuilder builder, bool starter)
    {
        if (starter)
            WrappedLine(builder, "<style=Footnote>" + StarterPlacements.PositionNote + "</style>");
    }

    internal static void BindingFields(UIPanelBuilder builder, ObservedBinding binding)
    {
        if (binding.Text != null)
        {
            if (binding.Caption != null)
                Field(builder, binding.Caption, Breakable(binding.Text));
            else
                PlainLabel(builder, Breakable(binding.Text));
            return;
        }
        foreach (var value in binding.Values)
        {
            var shown = Breakable(EnteredEditValues.Shown(value.Kind, value.Value));
            if (value.Kind is not (FieldKind.GameField or FieldKind.GameNumber))
            {
                Field(builder, binding.FieldCaption(value), shown);
                continue;
            }
            builder.AddLabel("<style=FieldLabel>" + Literal(binding.Group) + "</style> " + Literal(value.Key));
            builder.AddLabel(Literal(shown));
        }
    }

    internal void ReferenceField(UIPanelBuilder builder, ObservedReference reference) =>
        Field(builder, reference.Caption, Breakable(reference.Display(inventoryStale())));

    internal void ObservedBindings(
        UIPanelBuilder builder,
        IEnumerable<ObservedReference> references,
        IEnumerable<ObservedBinding> lines,
        bool showNoneIfEmpty = false,
        Action? beforeReferences = null,
        InteractiveBindings? interactive = null
    )
    {
        var refs = references.ToArray();
        var items = lines.ToArray();
        var fields = (interactive ?? InteractiveBindings.None).Fields.ToArray();
        var empty = refs.Length == 0 && items.Length == 0 && fields.Length == 0 && beforeReferences == null;
        if (!showNoneIfEmpty && empty)
            return;
        Section(builder, "Observed bindings");
        if (showNoneIfEmpty && empty)
            Line(builder, "None observed", null, null);
        beforeReferences?.Invoke();
        foreach (var reference in refs)
            ReferenceField(builder, reference);
        foreach (var line in items)
            BindingFields(builder, line);
        foreach (var field in fields)
            Field(builder, field.Key, Breakable(field.Value));
    }

    internal string StoredBindingReadout()
    {
        var selected = selectedRow();
        var at = selected?.MarkerLocation;
        if (selected == null || at == null)
            return "Unknown";
        if (String.IsNullOrWhiteSpace(at.Segment))
            return "Detached";
        return ReferenceReadout.Location(at, ReferenceReadout.Current(selected.MarkerLocationStatus, inventoryStale()));
    }

    ReferenceStatus MarkerIdReadoutStatus() =>
        selectedRow() is { } selected
            ? ReferenceReadout.Current(selected.MarkerIdStatus, inventoryStale())
            : ReferenceStatus.Unverified;

    internal void CurrentMarkerBinding(UIPanelBuilder builder, string? caption)
    {
        if (selectedRow() is not { } selected)
            return;
        var binding = Breakable(StoredBindingReadout());
        if (caption == null)
            builder.AddLabel(Literal(binding));
        else
            Field(builder, caption, binding);
        Field(
            builder,
            "Marker ID",
            Breakable(
                ReferenceReadout.Id(
                    ReferenceKind.Marker,
                    selected.MarkerId,
                    MarkerIdReadoutStatus(),
                    captionNamesKind: true
                )
            )
        );
        if (selected.MarkerType != null)
            Field(builder, "Marker type", selected.MarkerType);
        if (selected.MarkerNote != null)
            Field(builder, ObservedBinding.MarkerNoteCaption, Breakable(selected.MarkerNote));
    }

    internal TMP_Text? ValueRow(
        UIPanelBuilder builder,
        string caption,
        string? unit,
        IReadOnlyList<ValueColumn> columns,
        string[] values,
        int first,
        string? block,
        string? tip,
        Func<int, bool> numeric,
        Action<UIPanelBuilder>? accessory = null,
        float fieldWidth = 0,
        UiAct[]? valueActions = null
    )
    {
        var labels = columns.Select(column => column.Label).ToArray();
        if (accessory == null)
            FieldLabel(builder, EnteredEditValues.GroupCaption(caption, unit, block == null));
        else
            builder
                .HStack(row =>
                {
                    row.AddLabel(
                        "<style=FieldLabel>"
                            + Literal(EnteredEditValues.GroupCaption(caption, unit, block == null))
                            + "</style>",
                        text => text.verticalAlignment = VerticalAlignmentOptions.Bottom
                    );
                    row.Spacer();
                    accessory(row);
                })
                .Height(RowHeight);
        if (block != null)
        {
            var running = Literal(
                EnteredEditValues.RunningLine(labels, values.Skip(first).Take(labels.Length).ToArray(), unit)
            );
            if (valueActions == null)
                return Line(builder, running, caption, EditReasons.BlockedValueTip(block), 30)
                    .GetComponentInChildren<TMP_Text>(true);
            RectTransform? shown = null;
            HRow(
                builder,
                row =>
                {
                    shown = Line(row, running, caption, EditReasons.BlockedValueTip(block), 30);
                    shown.EqualFlexibleWidth(0);
                    foreach (var act in valueActions)
                        FitButton(ActButton(row, act), act.Label, act.Other);
                },
                30
            );
            return shown == null ? null : shown.GetComponentInChildren<TMP_Text>(true);
        }
        builder.HStack(row =>
        {
            row.ConfigureLayout(4f);
            for (var column = 0; column < labels.Length; column++)
            {
                var index = first + column;
                var label = labels[column];
                if (EnteredEditValues.HasBoxLabels(labels))
                    row.AddLabel("<style=FieldLabel>" + Literal(label) + "</style>", text =>
                            text.verticalAlignment = VerticalAlignmentOptions.Middle
                        )
                        .MinWidth(0f);
                var input = row.AddInputField(values[index], value => values[index] = value);
                var field = input.GetComponent<TMP_InputField>();
                field.onValueChanged.AddListener(value =>
                {
                    values[index] = value;
                    if (ReferenceEquals(values, edits.Binding))
                        edits.BindingChanged();
                    FieldsChanged();
                });
                if (ReferenceEquals(values, edits.Placement))
                {
                    edits.BindPlacementInput(index, field);
                    field.onSelect.AddListener(_ => edits.BeginNumericEdit(field));
                }
                if (ReferenceEquals(values, edits.Binding))
                    edits.BindInput(index, field);
                if (numeric(column))
                    AlignNumeric(input);
                input.Tooltip(EnteredEditValues.HasBoxLabels(labels) ? caption + " " + label : caption, tip);
                var layout = input.Ensure<LayoutElement>();
                layout.minWidth = 0;
                layout.preferredWidth = fieldWidth;
                layout.flexibleWidth = fieldWidth == 0 ? EnteredEditValues.FieldWeight(columns[column].Kind) : 0;
                layout.layoutPriority = 2;
            }
            if (fieldWidth > 0)
                row.Spacer();
            if (valueActions != null)
                foreach (var act in valueActions)
                    FitButton(ActButton(row, act), act.Label, act.Other);
        });
        return null;
    }

    internal void IdRow(
        UIPanelBuilder builder,
        string caption,
        string value,
        Action<string> change,
        string? block,
        string tip,
        string generatorTitle,
        string generatorTip,
        Func<string?> propose,
        bool expand = false
    )
    {
        const float width = 132,
            height = 30;
        value = value ?? "";
        void Update(string next)
        {
            if (next == value)
                return;
            value = next;
            change(next);
            FieldsChanged();
        }
        FieldLabel(builder, caption);
        HRow(
            builder,
            row =>
            {
                TMP_InputField? field = null;
                RectTransform input;
                if (block != null)
                    input = Line(row, Literal(value), caption, EditReasons.BlockedValueTip(block), height);
                else
                {
                    input = row.AddInputField(value, Update).Height(height).Tooltip(caption, tip);
                    field = input.GetComponent<TMP_InputField>();
                    FreeText(field);
                    field.onValueChanged.AddListener(Update);
                }
                if (expand)
                    input.EqualFlexibleWidth(width);
                else
                    input.Width(width);
                Button(row, ReplacementMarkerIdState.GenerateId, () =>
                    {
                        var proposal = propose();
                        if (proposal != null && field != null)
                            field.text = proposal;
                    })
                    .Inactive(block != null)
                    .Tooltip(generatorTitle, EditReasons.Tooltip(generatorTip, block));
            },
            height,
            spacer: !expand
        );
    }

    internal IConfigurableElement ActButton(UIPanelBuilder row, UiAct act, string? blocked = null)
    {
        var reason = blocked ?? act.Reason;
        var button = Button(row, act.Label, act.Run);
        FitButton(button, act.Label, act.Other);
        var title = act.Title ?? act.Label;
        if (act.Live == null)
        {
            button.Inactive(reason != null).Tooltip(title, EditReasons.Tooltip(act.Tip, reason));
        }
        else
        {
            var live = act.Live;
            var tip = act.Tip;
            button.Inactive(reason != null);
            button.RectTransform.Ensure<global::UI.Tooltips.UITooltipProvider>().DynamicTooltipInfo = () =>
                new TooltipInfo(title, EditReasons.Tooltip(tip, blocked ?? live()));
            typed.Add(() =>
            {
                if (button.RectTransform != null)
                    button.Inactive((blocked ?? live()) != null);
            });
        }
        return button;
    }

    internal static float FitButton(IConfigurableElement button, params string?[] labels)
    {
        var text = button.RectTransform.GetComponentInChildren<TMP_Text>(true);
        if (text == null)
            return 0;
        var widths = labels
            .Where(label => !String.IsNullOrEmpty(label))
            .Select(label => text.GetPreferredValues(label).x)
            .ToArray();
        if (widths.Length == 0 || widths.Any(width => !(width > 0)))
            return 0;
        var fit = ButtonWidth(widths);
        var fitter = button.RectTransform.GetComponent<ContentSizeFitter>();
        if (fitter != null)
            fitter.enabled = false;
        var layout = button.RectTransform.Ensure<LayoutElement>();
        layout.minWidth = layout.preferredWidth = fit;
        layout.flexibleWidth = 0;
        return fit;
    }

    internal IConfigurableElement ProblemButton(UIPanelBuilder builder, string label, Action action)
    {
        var button = Button(builder, label, action);
        var frame = button.RectTransform;
        var text = frame.GetComponentInChildren<TMP_Text>(true);
        FitButton(button, label);
        button.Height(RowHeight);
        var shorter = ShortLabel(label);
        frame.GetComponent<LayoutElement>().minWidth =
            shorter == label ? 0 : ButtonWidth(text.GetPreferredValues(shorter).x);
        text.textWrappingMode = TextWrappingModes.NoWrap;
        frame.gameObject.AddComponent<ProblemButtonText>().shown = (frame, text, label);
        return button;
    }

    internal RectTransform HelpButton(UIPanelBuilder row, HelpRegion region, string scope)
    {
        var open = LivePresentation.HelpRegion == region;
        var button = Button(row, "?", () => LivePresentation.ToggleHelp(region));
        if (FitButton(button, "?") == 0)
            button.Width(28);
        button.Tooltip(scope + " help", HelpButtonTip(region, scope, open));
        return button.RectTransform;
    }

    internal RectTransform TabHelpButton(UIPanelBuilder row, Func<(HelpRegion Region, string Scope)> current)
    {
        var button = Button(row, "?", () => LivePresentation.ToggleHelp(current().Region));
        if (FitButton(button, "?") == 0)
            button.Width(28);
        button.RectTransform.Ensure<global::UI.Tooltips.UITooltipProvider>().DynamicTooltipInfo = () =>
        {
            var (region, scope) = current();
            return new TooltipInfo(
                scope + " help",
                HelpButtonTip(region, scope, LivePresentation.HelpRegion == region)
            );
        };
        return button.RectTransform;
    }

    static string HelpButtonTip(HelpRegion region, string scope, bool open) =>
        open ? "Close the " + scope.ToLowerInvariant() + " help."
        : HelpCatalog.ForInspectorTab(region) && region != HelpRegion.CircuitEditor ? "Explain the " + scope + " tab."
        : "Explain the " + scope.ToLowerInvariant() + ".";

    internal const int FullLabelRowLimit = 3;

    internal RectTransform ActionRow(UIPanelBuilder builder, UiAct[] acts, string? blocked, bool fitFullLabels = false)
    {
        var shown = acts.Where(act => act.Label != null).ToArray();
        var wrap = fitFullLabels && shown.Length > FullLabelRowLimit;
        var actionRow = wrap ? WrappedActionRows(builder, shown, blocked) : ActionLine(builder, shown, blocked);
        return actionRow;
    }

    RectTransform WrappedActionRows(UIPanelBuilder builder, UiAct[] shown, string? blocked) =>
        builder.VStack(column =>
        {
            column.ConfigureLayout(ActionRowSpacing);
            for (var first = 0; first < shown.Length; first += FullLabelRowLimit)
            {
                var line = shown.Skip(first).Take(FullLabelRowLimit).ToArray();
                ActionLine(column, line, blocked);
            }
        });

    RectTransform ActionLine(UIPanelBuilder builder, UiAct[] shown, string? blocked)
    {
        var line = builder.HStack(row =>
        {
            row.ConfigureLayout(ActionRowSpacing);
            var buttons = new List<IConfigurableElement>();
            var widths = new List<float>();
            foreach (var act in shown)
            {
                var button = ActButton(row, act, blocked);
                buttons.Add(button);
                widths.Add(FitButton(button, act.Label, act.Other));
            }
            if (widths.Count != 0 && widths.All(width => width > 0) && !RowFits(widths))
                for (var i = 0; i < shown.Length; i++)
                {
                    var shorter = ShortLabel(shown[i].Label);
                    if (shorter == shown[i].Label)
                        continue;
                    foreach (var text in buttons[i].RectTransform.GetComponentsInChildren<TMP_Text>(true))
                        text.text = shorter;
                    FitButton(buttons[i], shorter);
                }
            row.Spacer();
        });
        line.ChildrenKeepHeight().Height(RowHeight);
        return line;
    }

    internal static RectTransform MessageSlot(UIPanelBuilder builder, string? source, string markup, bool older)
    {
        var label = builder
            .AddLabel(
                (older ? "<alpha=#80>" : "")
                    + (String.IsNullOrEmpty(source) ? "" : "<b>" + Literal(source) + "</b> ")
                    + markup
            )
            .TextWrap(TextOverflowModes.Overflow, TextWrappingModes.Normal);
        foreach (var text in label.GetComponentsInChildren<TMP_Text>(true))
            text.margin = new Vector4(0, 0, 4, 0);
        return label;
    }

    internal static string? ToneColor(StatusTone tone) =>
        tone == StatusTone.Good ? Green
        : tone == StatusTone.Warning ? Amber
        : tone == StatusTone.Bad ? Red
        : null;

    internal static string ToneMarkup(string text, StatusTone tone) =>
        ToneColor(tone) is { } color ? Tint(color, text) : Literal(text);

    internal static void ToneLabel(UIPanelBuilder builder, string text, StatusTone tone) =>
        builder.AddLabel(ToneMarkup(text, tone));

    internal void LiveToneLabel(UIPanelBuilder builder, Func<(string Text, StatusTone Tone)> read)
    {
        string Markup()
        {
            var (text, tone) = read();
            return ToneMarkup(text, tone);
        }
        var label = builder.AddLabel(Markup()).GetComponentInChildren<TMP_Text>(true);
        AddTyped(() =>
        {
            if (label != null)
                label.text = Markup();
        });
    }

    internal static string BadgeMarkup(InventoryPresentationState.Badge badge) =>
        "<color=" + ToneColor(badge.Tone) + "><b><size=90%>" + badge.Text + "</size></b></color>";

    internal static RectTransform AddLampDot(RectTransform lamp, string color)
    {
        if (lampSprite == null)
        {
            const int size = 32;
            var height = Mathf.RoundToInt(size * (LampDot + LampRaise) / LampDot);
            var texture = new Texture2D(size, height, TextureFormat.RGBA32, false)
            {
                name = "CrankyAnt Scene Patcher lamp",
                hideFlags = HideFlags.DontSave,
                wrapMode = TextureWrapMode.Clamp,
            };
            var pixels = new Color32[size * height];
            for (var y = 0; y < height; y++)
            for (var x = 0; x < size; x++)
            {
                var distance = Mathf.Sqrt(
                    (x + 0.5f - size * 0.5f) * (x + 0.5f - size * 0.5f)
                        + (y + 0.5f - (height - size * 0.5f)) * (y + 0.5f - (height - size * 0.5f))
                );
                pixels[y * size + x] = new Color32(
                    255,
                    255,
                    255,
                    (byte)(255 * Mathf.Clamp01(size * 0.5f - 0.5f - distance))
                );
            }
            texture.SetPixels32(pixels);
            texture.Apply();
            lampSprite = Sprite.Create(texture, new Rect(0, 0, size, height), new Vector2(0.5f, 0.5f), 100f);
            lampSprite.name = texture.name;
            lampSprite.hideFlags = HideFlags.DontSave;
        }
        var ui = LayerMask.NameToLayer("UI");
        var dot = new GameObject("Lamp dot", typeof(RectTransform), typeof(Image))
        {
            layer = ui >= 0 ? ui : lamp.gameObject.layer,
        };
        dot.transform.SetParent(lamp, false);
        dot.transform.SetAsFirstSibling();
        var image = dot.GetComponent<Image>();
        image.sprite = lampSprite;
        image.preserveAspect = true;
        image.raycastTarget = true;
        image.color = ColorUtility.TryParseHtmlString(color, out var parsed) ? parsed : Color.white;
        var layout = dot.AddComponent<LayoutElement>();
        layout.minWidth = layout.preferredWidth = LampDot;
        layout.minHeight = layout.preferredHeight = LampDot + LampRaise;
        layout.flexibleWidth = 0;
        layout.flexibleHeight = 0;
        return (RectTransform)dot.transform;
    }

    internal void DrawBindingProposal(UIPanelBuilder builder, string[] fields, string? block)
    {
        var selected = selectedRow();
        if (
            selected?.MarkerLocation is not { } marker
            || String.IsNullOrWhiteSpace(marker.Segment)
            || !(selected.Handle is GameObject source)
            || source == null
        )
            return;
        var graphAvailable = trackBindings.GraphAvailable;
        if (graphAvailable)
        {
            if (
                !selected.MarkerOffTrack
                && !new TrackReading(marker, trackBindings.SegmentLengths(marker.Segment), TrackMargin.File).OffTrack
            )
                return;
        }
        else if (selected.MarkerLocationStatus != ReferenceStatus.Missing)
            return;

        Section(builder, "Track location proposal");
        if (!graphAvailable)
        {
            PlainLabel(builder, "The track graph is unavailable. You can enter the track location manually.");
            return;
        }
        var point = NativeInventory.MapPosition(source.transform);
        BindingProposal proposal;
        try
        {
            proposal = trackBindings.Propose(new double[] { point.x, point.y, point.z });
        }
        catch (Exception e)
        {
            PatcherLog.Debug(
                "Couldn't look up a track binding proposal: " + PatcherLog.Reason(e, useBaseException: true)
            );
            PlainLabel(
                builder,
                "The patcher couldn't check the track near this marker. You can enter the track location manually."
            );
            return;
        }
        if (proposal.Candidates.Count == 0)
        {
            PlainLabel(
                builder,
                "No enabled track is within 25 m of this marker. Enter the track location manually or select a segment in the world."
            );
            return;
        }
        PlainLabel(
            builder,
            proposal.Candidates.Count == 1
                ? "Use this location to fill the fields."
                : "Select one of the proposed track locations to fill the fields."
        );
        foreach (var at in proposal.Candidates)
        {
            PlainLabel(builder, Breakable(ReferenceReadout.Location(at, ReferenceStatus.Observed)));
            ActButton(builder, Slot("Use location", "Fill the fields with this track location.", block, () =>
                {
                    fields[0] = at.Segment;
                    fields[1] = at.End;
                    fields[2] = DisplayText.Number(at.Distance);
                    Presentation?.RequestRefresh();
                }));
        }
    }
}
