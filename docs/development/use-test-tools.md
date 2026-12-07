<!-- SPDX-FileCopyrightText: 2026 CrankyAnt -->
<!-- SPDX-License-Identifier: MIT -->
# Use the development tools

How to build a helper mod from `Tools/` and use it in a test home. [test-tools.md](test-tools.md) describes each tool.

## Build a tool

Build the tool outside the repository against the installed game assemblies:

```powershell
dotnet build Tools/<Tool> -c Release -p:GameManaged="<Railroader_Data/Managed>" -p:BuildArtifactsRoot="<dir>"
```

## Install a tool in a test home

1. Copy `Info.json` and the tool's DLL from the build output into a folder named after the tool under the test home's `Mods` directory.
1. Enable DLL mods in the test profile.

## Inspect renderers with VisualPartsViewer

1. In the Map Editor, press <kbd>Ctrl</kbd>+<kbd>F7</kbd> to open the window.
1. Enter the full hierarchy path and click **Inspect**. Start the path with the scene name, as Scene Patcher's **Identity** shows it, or with a root object of a loaded scene. For Ela, use `BushnellWhittier-MapManager/World/Large Scenery/Ela/Ela Bridge`, then `BushnellWhittier-MapManager/World/Large Scenery/Ela/Ela Bridge Scenery`.
1. Click **Hide** or **Hide group** to see what disappears.
1. Click **Restore all** when you're done. Closing the window, inspecting another path, or unloading the map also restores the hidden renderers.
