// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using RailroaderScenePatcher.Core.PatchFiles;
using UI;
using UI.Builder;
using UnityEngine;
using UnityEngine.UI;

namespace RailroaderScenePatcher.UI.Window;

internal static class CombinationList
{
    const string Needs = "Select two or more mod features in this list",
        AlreadyTied = "This combination is already in the list";

    internal static Action Attach(ScenePatcherUi ui, UIPanelBuilder row, RectTransform under, ModFeatureSubject subject)
    {
        var features = subject.Catalogue.Choices.Where(feature => !feature.IsCombination).ToArray();
        var chosen = new List<ModFeature>();
        var open = false;
        var rect = row.AddOptionsDropdown(Array.Empty<DropdownMenu.RowData>(), _ => { });
        PutUnder();
        var list = rect.GetComponent<DropdownMenu>();
        var scroll = rect.GetComponentInChildren<ScrollRect>(true);
        RectTransform? button = null;
        list.Shown += () => open = true;
        list.Hidden += Closed;
        row.AddObserver(ui.LivePresentation.TrackMenu(() => open, () => list.Hidden -= Closed));
        return () =>
        {
            if (button != null)
                UnityEngine.Object.Destroy(button.gameObject);
            list.Configure(Enumerable.Range(1, features.Length).Select(RowOf).Prepend(WidestRow()).ToArray(), Pick);
            KeepInSight(button = list.GetRowRect(0));
            Redraw();
            list.Show();
        };

        DropdownMenu.RowData WidestRow() =>
            new(ModFeatureRow.AddCombination, ModFeatureSubject.CannotCombine, submenu: true);

        DropdownMenu.RowData RowOf(int index)
        {
            if (index == 0)
            {
                var tied = chosen.Count > 1 && subject.IsTiedToAll(ModFeature.Combining(chosen));
                return new DropdownMenu.RowData(
                    ModFeatureRow.AddCombination,
                    tied ? AlreadyTied : Needs,
                    chosen.Count < 2 || tied,
                    keepsOpen: true
                );
            }
            var feature = features[index - 1];
            var isChosen = chosen.Contains(feature);
            var fits = isChosen || subject.Catalogue.CanBeOnTogether(chosen.Append(feature));
            return new DropdownMenu.RowData(
                DropdownMenu.CheckFor(isChosen),
                ScenePatcherUi.Literal(subject.Catalogue.NameOf(feature)),
                fits ? null : ModFeatureSubject.CannotCombine,
                !fits,
                keepsOpen: true
            );
        }

        void Pick(int index)
        {
            if (index == 0)
            {
                var combination = ModFeature.Combining(chosen);
                list.Hide();
                ui.LivePresentation.Action(() => subject.Add(combination))();
                return;
            }
            var feature = features[index - 1];
            if (!chosen.Remove(feature))
                chosen.Add(feature);
            var picked = list.GetRowRect(index);
            var before = picked.anchoredPosition.y;
            Redraw();
            LayoutRebuilder.ForceRebuildLayoutImmediate(scroll.content);
            scroll.content.anchoredPosition += new Vector2(0, before - picked.anchoredPosition.y);
        }

        void Redraw()
        {
            for (var i = 0; i <= features.Length; i++)
            {
                var index = i;
                var (row, data) = (list.GetRowRect(i), RowOf(i));
                row.GetComponent<DropdownMenuItem>().Configure(data, () => Pick(index));
                if (button != null && row != button)
                    row.SetSizeWithCurrentAnchors(
                        RectTransform.Axis.Vertical,
                        data.Subtitle == null ? DropdownMenu.RowHeight : button.rect.height
                    );
            }
        }

        void KeepInSight(RectTransform top)
        {
            var below = (RectTransform)scroll.transform;
            var (margin, height) = (below.offsetMin.x, top.rect.height);
            top.SetParent(below.parent, false);
            top.anchorMin = new Vector2(0, 1);
            top.anchorMax = Vector2.one;
            top.offsetMin = new Vector2(margin, -margin - height);
            top.offsetMax = new Vector2(-margin, -margin);
            below.offsetMax = new Vector2(-margin, -margin - height);
        }

        void Closed()
        {
            open = false;
            chosen.Clear();
        }

        void PutUnder()
        {
            foreach (var graphic in rect.GetComponentsInChildren<Graphic>(false))
                graphic.enabled = false;
            var layout = rect.GetComponent<LayoutElement>();
            if (layout == null)
                layout = rect.gameObject.AddComponent<LayoutElement>();
            layout.ignoreLayout = true;
            rect.SetParent(under, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
