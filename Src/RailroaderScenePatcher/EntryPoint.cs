// SPDX-FileCopyrightText: 2026 CrankyAnt
// SPDX-License-Identifier: MIT
using Railroader.Modding;
using RailroaderScenePatcher.Session;

namespace RailroaderScenePatcher;

public sealed class EntryPoint : IModEntryPoint, IWorldLifecycle
{
    readonly PatcherLifecycle lifecycle = new PatcherLifecycle();

    public void OnModLoad(IModContext context) => lifecycle.Load(context);

    public void OnWorldLoad() => lifecycle.WorldLoad();

    public void OnWorldUnload() => lifecycle.WorldUnload();

    public void OnModUnload() => lifecycle.Unload();
}
