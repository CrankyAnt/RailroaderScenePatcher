// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace CameraHelper;

internal readonly struct PointerPlace
{
    public PointerPlace(double fromLeft, double fromTop, int width, int height)
    {
        FromLeft = fromLeft;
        FromTop = fromTop;
        Width = width;
        Height = height;
    }

    public readonly double FromLeft,
        FromTop;
    public readonly int Width,
        Height;
}

internal static class GameWindow
{
    static readonly uint Own = (uint)Process.GetCurrentProcess().Id;

    public static bool Focused => Front(out _);

    public static PointerPlace? Pointer()
    {
        if (
            !Front(out var window)
            || !Size(window, out var width, out var height)
            || !GetCursorPos(out var p)
            || !ScreenToClient(window, ref p)
        )
            return null;
        return new PointerPlace((double)p.X / width, (double)p.Y / height, width, height);
    }

    public static bool MovePointer(double fromLeft, double fromTop)
    {
        if (!Front(out var window) || !Size(window, out var width, out var height))
            return false;
        var p = new Point { X = (int)Math.Round(fromLeft * width), Y = (int)Math.Round(fromTop * height) };
        return ClientToScreen(window, ref p) && SetCursorPos(p.X, p.Y);
    }

    static bool Front(out IntPtr window)
    {
        window = GetForegroundWindow();
        return window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 && process == Own;
    }

    static bool Size(IntPtr window, out int width, out int height)
    {
        var known = GetClientRect(window, out var area);
        width = area.Right;
        height = area.Bottom;
        return known && width > 0 && height > 0;
    }

    struct Point
    {
        public int X,
            Y;
    }

    struct Area
    {
        public int Left,
            Top,
            Right,
            Bottom;
    }

    [DllImport("user32.dll")]
    static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    static extern bool GetClientRect(IntPtr window, out Area area);

    [DllImport("user32.dll")]
    static extern bool GetCursorPos(out Point point);

    [DllImport("user32.dll")]
    static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    static extern bool ScreenToClient(IntPtr window, ref Point point);

    [DllImport("user32.dll")]
    static extern bool ClientToScreen(IntPtr window, ref Point point);
}
