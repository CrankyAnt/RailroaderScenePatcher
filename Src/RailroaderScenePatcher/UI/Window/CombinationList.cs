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
        list.Shown += () => open = true;
        list.Hidden += Closed;
        row.AddObserver(ui.LivePresentation.TrackMenu(() => open, () => list.Hidden -= Closed));
        return () =>
        {
            list.Configure(Enumerable.Range(0, features.Length + 1).Select(RowOf).ToArray(), Pick);
            list.Show();
        };

        DropdownMenu.RowData RowOf(int index)
        {
            if (index == 0)
            {
                var tied = chosen.Count > 1 && subject.Features.Contains(ModFeature.Combining(chosen));
                return new DropdownMenu.RowData(
                    ModFeatureRow.AddCombination,
                    tied ? AlreadyTied : Needs,
                    chosen.Count < 2 || tied,
                    keepsOpen: true
                );
            }
            var feature = features[index - 1];
            var isChosen = chosen.Contains(feature);
            return new DropdownMenu.RowData(
                DropdownMenu.CheckFor(isChosen),
                ScenePatcherUi.Literal(subject.Catalogue.NameOf(feature)),
                null,
                !isChosen && !subject.Catalogue.CanBeOnTogether(chosen.Append(feature)),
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
            Redraw();
        }

        void Redraw()
        {
            for (var i = 0; i <= features.Length; i++)
            {
                var index = i;
                list.GetRowRect(i).GetComponent<DropdownMenuItem>().Configure(RowOf(i), () => Pick(index));
            }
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
