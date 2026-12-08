// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using RailroaderScenePatcher.Core.Editing;
using TMPro;
using UI.Builder;
using UI.Common;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window {
    internal static class InactiveStyle {
        // Disables the control and dims its text, so an inactive control looks inactive.
        internal static IConfigurableElement Inactive(this IConfigurableElement element, bool inactive) {
            element.Disable(inactive);
            try {
                foreach (var text in element.RectTransform.GetComponentsInChildren<TMP_Text>(true)) {
                    text.alpha = inactive ? CommandBand.InactiveAlpha : 1f;
                }
            } catch { }
            return element;
        }
    }

    internal static class UiComponents {
        // The object's component of this type, added when it has none.
        internal static T Ensure<T>(this GameObject go) where T : Component => go.GetComponent<T>() ?? go.AddComponent<T>();

        internal static T Ensure<T>(this Component c) where T : Component => c.gameObject.Ensure<T>();
    }

    internal static class ConfirmDialog {
        // Shows the game's modal alert with a title, a body and the buttons the caller adds. The caller's buttons get
        // the action that closes the alert.
        internal static void Show(
            string title, string body, int width, Action<UIPanelBuilder, Action> buttons,
            Action<Action> onCancel = null, Action<UIPanelBuilder> extraContent = null, bool escapeDismisses = true) {
            ModalAlertController.Present((builder, dismiss) => {
                builder.ConfigureLayout(16f);
                builder.AddLabel(title, text => {
                    text.fontSize = 22f;
                    text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                });
                builder.AddLabel(body, text => {
                    text.fontSize = 18f;
                    text.horizontalAlignment = HorizontalAlignmentOptions.Center;
                });
                extraContent?.Invoke(builder);
                builder.AlertButtons(row => buttons(row, dismiss));
            }, escapeDismisses: escapeDismisses, width: width, onCancel: onCancel);
        }
    }
}
