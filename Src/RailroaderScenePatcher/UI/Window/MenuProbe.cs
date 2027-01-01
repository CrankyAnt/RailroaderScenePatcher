// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;
using System.Linq;
using global::UI;
using global::UI.Builder;
using UnityEngine;

namespace RailroaderScenePatcher.UI.Window;

// Throwaway prototype for issue 304: the game's drop-down menu with 27 rows that stay open.
internal static class MenuProbe
{
    static readonly HashSet<int> ticked = new() { 0 };

    internal static void Draw(UIPanelBuilder builder)
    {
        Menu(builder, "A: click only", null);
        Menu(builder, "B: update the row", Row);
        Menu(builder, "C: configure again", Again);
        Menu(builder, "D: rebuild window", (_, _, _) => builder.Rebuild());
        var children = Enumerable
            .Range(1, 5)
            .Select(i =>
                MenuItem.Action(
                    "Submenu part " + i,
                    () => Log("submenu leaf " + i + " chosen"),
                    check: i == 1 ? DropdownMenu.CheckState.Checked : DropdownMenu.CheckState.Unchecked
                )
            )
            .ToArray();
        builder.AddMenuDropdown(
            new[]
            {
                MenuItem.Submenu("A row with a submenu", children),
                MenuItem.Action("A plain row", () => Log("plain row chosen")),
            },
            "SP304",
            caption: "E: submenu"
        );
    }

    static DropdownMenu.RowData Data(int i) =>
        new(
            ticked.Contains(i) ? DropdownMenu.CheckState.Checked : DropdownMenu.CheckState.Unchecked,
            "Bryson West yard extension with industry sidings and passing track "
                + (i + 1).ToString("00", System.Globalization.CultureInfo.InvariantCulture),
            null,
            keepsOpen: true
        );

    static DropdownMenu.RowData[] Rows() => Enumerable.Range(0, 27).Select(Data).ToArray();

    static void Menu(UIPanelBuilder builder, string caption, Action<DropdownMenu, int, Action<int>>? after)
    {
        DropdownMenu? menu = null;
        Action<int> click = _ => { };
        click = index =>
        {
            if (!ticked.Remove(index))
                ticked.Add(index);
            Log(caption + ": row " + (index + 1) + " ticked=" + ticked.Contains(index));
            after?.Invoke(menu!, index, click);
        };
        menu = builder.AddOptionsDropdown(Rows(), click, caption: caption).GetComponent<DropdownMenu>();
    }

    static void Row(DropdownMenu menu, int index, Action<int> click) =>
        menu.GetRowRect(index).GetComponent<DropdownMenuItem>().Configure(Data(index), () => click(index));

    static void Again(DropdownMenu menu, int index, Action<int> click) => menu.Configure(Rows(), click);

    static void Log(string text) => Debug.Log("[SP304] menu: " + text);
}
