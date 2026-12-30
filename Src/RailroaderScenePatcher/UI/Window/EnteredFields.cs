// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class EnteredFields(EnteredValues values, Action<EnteredKind> changed, Action ended)
{
    readonly Dictionary<EnteredGroup, TMP_InputField?[]> inputs = values.Groups.ToDictionary(
        group => group,
        group => new TMP_InputField?[group.Texts.Length]
    );
    TMP_InputField? left;
    int leftFrame;
    bool open;

    internal bool Bind(string[] texts, int index, TMP_InputField field)
    {
        if (values.Groups.FirstOrDefault(group => ReferenceEquals(group.Texts, texts)) is not { } group)
            return false;
        inputs[group][index] = field;
        if (open)
            Open(field);
        field.onSelect.AddListener(_ => values.Begin(group, index));
        field.onValueChanged.AddListener(text =>
        {
            if (field.isFocused)
                values.Begin(group, index);
            texts[index] = text;
            changed(group.Kind);
        });
        void End(EnteredEnd end)
        {
            if (!values.TypingIn(group, index))
                return;
            left = field;
            leftFrame = Time.frameCount;
            values.End(end);
            Show();
            ended();
        }
        void Leave(string text) => End(field.wasCanceled ? EnteredEnd.Escape : EnteredEnd.Leave);
        field.onSubmit.AddListener(_ => End(EnteredEnd.Enter));
        field.onEndEdit.AddListener(Leave);
        field.onDeselect.AddListener(Leave);
        return true;
    }

    internal void Land() => Refresh(values.Land());

    internal bool LandBefore(Action next)
    {
        var ending = values.Typing;
        var landed = values.LandBefore(next);
        if (ending)
            Refresh();
        return landed;
    }

    internal void Release() => Refresh(values.Release());

    void Refresh(EnteredResult result)
    {
        if (result != EnteredResult.None)
            Refresh();
    }

    void Refresh()
    {
        Show();
        ended();
    }

    internal void KeepOpen(bool keep)
    {
        if (open == keep)
            return;
        open = keep;
        foreach (var field in Inputs())
            if (keep)
                Open(field);
            else
                field.Ensure<CanvasGroup>().ignoreParentGroups = false;
    }

    static void Open(TMP_InputField field)
    {
        var group = field.Ensure<CanvasGroup>();
        group.interactable = false;
        group.ignoreParentGroups = true;
        group.interactable = true;
    }

    internal bool Has(GameObject? focused) => focused != null && Inputs().Any(field => field.gameObject == focused);

    internal bool OpenAt(Vector2 point, Camera? camera) =>
        open && Inputs().Any(field => Contains(field, point, camera) && ScrolledIntoView(field, point, camera));

    static bool ScrolledIntoView(TMP_InputField field, Vector2 point, Camera? camera)
    {
        var scroll = field.GetComponentInParent<ScrollRect>();
        return scroll == null || Contains(scroll, point, camera);
    }

    static bool Contains(Component area, Vector2 point, Camera? camera) =>
        RectTransformUtility.RectangleContainsScreenPoint((RectTransform)area.transform, point, camera);

    IEnumerable<TMP_InputField> Inputs()
    {
        foreach (var fields in inputs.Values)
        foreach (var field in fields)
            if (field != null && field.isActiveAndEnabled)
                yield return field;
    }

    internal void Show()
    {
        foreach (var pair in inputs)
            for (var i = 0; i < pair.Value.Length; i++)
            {
                var input = pair.Value[i];
                var text = pair.Key.Texts[i];
                if (input != null && !values.TypingIn(pair.Key, i) && input.text != text)
                    input.SetTextWithoutNotify(text);
            }
    }

    internal void ReleaseKeyboard()
    {
        var field = left;
        if (field == null || Time.frameCount <= leftFrame + WindowInput.FocusFrames)
            return;
        left = null;
        var events = EventSystem.current;
        if (events != null && !field.isFocused && events.currentSelectedGameObject == field.gameObject)
            events.SetSelectedGameObject(null);
    }
}
