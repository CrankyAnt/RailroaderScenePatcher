// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.Editing;
using RailroaderScenePatcher.Core.Scene;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RailroaderScenePatcher.UI.Window;

internal sealed class EnteredFields(
    EnteredValues values,
    Func<SceneObservation?> selected,
    Action<EnteredKind> changed,
    Action ended
)
{
    readonly Dictionary<EnteredGroup, TMP_InputField?[]> inputs = values.Groups.ToDictionary(
        group => group,
        group => new TMP_InputField?[group.Texts.Length]
    );
    TMP_InputField? left;
    int leftFrame;

    internal bool Bind(string[] texts, int index, TMP_InputField field)
    {
        if (values.Groups.FirstOrDefault(group => ReferenceEquals(group.Texts, texts)) is not { } group)
            return false;
        inputs[group][index] = field;
        field.onSelect.AddListener(_ => values.Begin(group, index, selected()));
        field.onValueChanged.AddListener(text =>
        {
            if (field.isFocused)
                values.Begin(group, index, selected());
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

    internal void Land()
    {
        if (values.End(EnteredEnd.Leave) == EnteredResult.None)
            return;
        Show();
        ended();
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
