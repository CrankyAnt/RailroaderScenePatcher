// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Collections.Generic;

namespace RailroaderScenePatcher.Core.Editing;

internal static class PanelPlacement
{
    internal const float FallbackBelow = 600;
    internal const float HelpWidth = 610;
    internal const float HelpMargin = 8;

    internal struct Area
    {
        internal float X,
            Y,
            Width,
            Height;
        internal bool TopRight;
    }

    internal static Area HelpSize(
        Func<float, float> contentHeight,
        float screenHeight,
        float frame,
        float minimumHeight
    )
    {
        var most = Math.Max(minimumHeight, screenHeight - frame - 2 * HelpMargin);
        return new Area
        {
            Width = HelpWidth,
            Height = Math.Max(minimumHeight, Math.Min(contentHeight(HelpWidth), most)),
        };
    }

    internal static Area HelpPlace(
        float panelLeft,
        float panelRight,
        float width,
        float height,
        float screenWidth,
        float screenHeight,
        float gap,
        Area? titleBar
    ) => Beside(panelLeft, panelRight, gap, width, height, screenWidth, screenHeight, gap, titleBar);

    internal static Area Beside(
        float panelLeft,
        float panelRight,
        float anchorTop,
        float width,
        float height,
        float screenWidth,
        float screenHeight,
        float gap
    )
    {
        float x;
        if (panelRight + gap + width <= screenWidth)
            x = panelRight + gap;
        else if (panelLeft - gap - width >= 0)
            x = panelLeft - gap - width;
        else
            x = screenWidth - panelRight >= panelLeft ? Math.Max(0, screenWidth - width) : 0;
        var y = Math.Max(0, Math.Min(anchorTop, screenHeight - height));
        return new Area
        {
            X = x,
            Y = y,
            Width = width,
            Height = height,
        };
    }

    internal static Area Beside(
        float panelLeft,
        float panelRight,
        float anchorTop,
        float width,
        float height,
        float screenWidth,
        float screenHeight,
        float gap,
        Area? titleBar
    )
    {
        var area = Beside(panelLeft, panelRight, anchorTop, width, height, screenWidth, screenHeight, gap);
        if (!(titleBar is Area bar) || bar.Width <= 0 || bar.Height <= 0)
            return area;
        var overlaps =
            area.X < bar.X + bar.Width
            && area.X + area.Width > bar.X
            && area.Y < bar.Y + bar.Height
            && area.Y + area.Height > bar.Y;
        if (!overlaps)
            return area;
        area.Y = Math.Min(bar.Y + bar.Height + gap, screenHeight);
        area.Height = Math.Max(0, Math.Min(area.Height, screenHeight - area.Y));
        return area;
    }

    internal static Area? Within(Area current, float screenWidth, float screenHeight)
    {
        if (current.Width <= 0 || current.Height <= 0)
            return null;
        const float slack = 0.5f;
        if (
            current.X >= -slack
            && current.Y >= -slack
            && current.X + current.Width <= screenWidth + slack
            && current.Y + current.Height <= screenHeight + slack
        )
            return current;
        float width = Math.Min(current.Width, screenWidth),
            height = Math.Min(current.Height, screenHeight);
        return new Area
        {
            X = Math.Max(0, Math.Min(current.X, screenWidth - width)),
            Y = Math.Max(0, Math.Min(current.Y, screenHeight - height)),
            Width = width,
            Height = height,
        };
    }

    internal static Area Default(
        float screenWidth,
        float screenHeight,
        float scale,
        float mapEditorLeft,
        float mapEditorWidth,
        float mapEditorBottom,
        float topRightBottom,
        float defaultWidth,
        float defaultHeight,
        float minimumHeight
    )
    {
        float width = defaultWidth * scale,
            x = 0,
            top = screenHeight - defaultHeight * scale;
        if (mapEditorWidth > 0)
        {
            x = mapEditorLeft;
            width = Math.Max(width, mapEditorWidth);
            top = mapEditorBottom;
        }
        width = Math.Min(width, screenWidth);
        var below = screenHeight - top;
        var minimum = minimumHeight * scale;
        var belowAtDefaultScale = screenHeight - mapEditorBottom / scale;
        if (mapEditorWidth > 0 && (belowAtDefaultScale < FallbackBelow || below < minimum))
        {
            var remaining = screenHeight - topRightBottom;
            var height = Math.Max(minimum, Math.Min(remaining, Math.Max(defaultHeight * scale, below)));
            height = Math.Min(height, screenHeight);
            return new Area
            {
                X = screenWidth - width,
                Y = Math.Min(topRightBottom, screenHeight - height),
                Width = width,
                Height = height,
                TopRight = true,
            };
        }
        if (below < minimum)
        {
            below = Math.Min(minimum, screenHeight);
            top = screenHeight - below;
        }
        return new Area
        {
            X = Math.Max(0, Math.Min(x, screenWidth - width)),
            Y = Math.Max(0, top),
            Width = width,
            Height = below,
        };
    }

    internal static float OccupiedBelow(float columnLeft, float columnRight, IEnumerable<Area> occupied, float limit)
    {
        var rectangles = new List<Area>(occupied);
        var edge = 0f;
        for (var moved = true; moved; )
        {
            moved = false;
            foreach (var r in rectangles)
            {
                if (r.Width <= 0 || r.Height <= 0 || r.X >= columnRight || r.X + r.Width <= columnLeft)
                    continue;
                if (r.Y > edge + 1 || r.Y + r.Height <= edge || r.Y + r.Height > limit)
                    continue;
                edge = r.Y + r.Height;
                moved = true;
            }
        }
        return edge;
    }
}
