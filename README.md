# Railroader Scene Patcher

Railroader Scene Patcher is a DLL mod for Railroader. Use it in Railroader's native map editor to edit scene objects that map data doesn't cover, or install it when a mod you play with requires it.

Author: CrankyAnt

## Download

Download the latest release package from [GitHub Releases](https://github.com/CrankyAnt/RailroaderScenePatcher/releases). Download the mod release package rather than a repository source archive; Railroader needs the built mod folder containing `Info.json` and `RailroaderScenePatcher.dll`.

## What this mod does

In Railroader's native map editor, map modders can move, rotate, disable, or duplicate supported scene objects such as signs, bridges, stations, spawn points, and grade crossings, and repair broken track bindings or crossing detection. The patcher saves those changes with the mod and applies them when a player loads the scene target map or a layered map that includes it. Use Railroader's native map editor for native map data such as track, terrain, and industry spans.

## Compatibility

- **Game version.** The patcher requires Railroader 0.6.3 or later. If Steam's default branch has an earlier version, switch to the Experimental branch. In your Steam Library, right-click Railroader and click **Properties**. Under **Game Versions & Betas**, select **experimental** and wait for Steam to finish downloading the update. See [Railroader's Experimental branch instructions](https://docs.railroadergame.com/experimental/#switching-to-experimental).
- **Platform.** Railroader's [Steam page](https://store.steampowered.com/app/1683150/Railroader/) lists 64-bit Windows. The installation steps below are for Windows.
- **Dependencies.** The patcher requires no other mods. Mods that ship scene patches list Railroader Scene Patcher as a required dependency.
- **Multiplayer.** The host and each client apply scene changes locally when they load the scene target map or a layered map that includes it. The host and each client must install the required versions of the mod and the patcher and enable DLL mods on their own computer. Multiplayer has been tested with a host and one client. See [how each peer applies changes](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki/Scene-patch-file-v1#application-on-each-peer).

Scene edits have been tested on the base-game map (`rr/bushnell-whittier`, terrain tile set `rr/nc-bryson`) and maps that include it as a map layer. In a play test on Everett, the patcher warned that it was skipping a scene patch file for the base-game map. The Everett map and save stayed intact. Scene edits on maps with other terrain tile sets, including Everett, still need testing.

## Install and enable the patcher

1. Install the mod you want to use and the version of Railroader Scene Patcher it requires. If either comes as a ZIP file, extract it first. Put each mod folder in `Documents\Railroader\Mods`, with `Info.json` directly inside the mod folder. If you changed [Railroader's home directory](https://docs.railroadergame.com/game/home-directory/), use its `Mods` folder.
2. In Railroader, open **Preferences**, select **Features**, and find the **Experimental** section. Turn on **Allow DLL Mods** and confirm the change when prompted. This setting lets Railroader run DLL mods on your computer. Only install DLL mods from authors you trust.
3. Quit and reopen Railroader after installing the files, changing DLL permission, or replacing the patcher's DLL. Railroader needs a full restart to pick up those changes.
4. On the main menu, click **Mods** to open **Manage Mods**. Enable the mod that requires the patcher and click **Apply**. Railroader enables its installed dependency automatically. To use the patcher on its own in the Map Editor, enable **Scene Patcher** directly. If a dependency is missing, incompatible, or blocked by DLL permission, check the reason shown in **Manage Mods**.

To remove the patcher, disable it and any mods that require it in **Manage Mods**, quit Railroader, and delete its folder from `Documents\Railroader\Mods`.

See Railroader's [mod installation guide](https://docs.railroadergame.com/modding/installing-mods/) and [DLL mod settings](https://docs.railroadergame.com/modding/dll-mods/).

## Updates

When the game starts, the patcher checks GitHub for a newer stable release. If there is one, the main menu shows a message with a button that opens the download page. You get the message once per version. The patcher doesn't download or install updates. The request contains no information about you, your mods, or your saves, but GitHub sees your IP address, as any website does.

To turn off the check, open **Preferences** and select the **Mods** tab. In the **Scene Patcher** section, turn off **Check for updates**.

## For map modders

See the [modder manual](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki) for editing and distributing your own scene changes.

## Limitations

The patcher applies the scene patch files in Railroader's load order. If mods set different values for the same setting of an existing scene object, the patcher uses the value from the mod that loads last. During play, the **Log** then shows an overlap notice with the object, the setting, and the mods, unless one of the mods requires the other.

On some maps, all the scene objects the patcher checks are created by the game while the map is running. The patcher lists no objects to edit on those maps, and its window explains why.

## Diagnostics

If a scene change fails to apply, look for a **Railroader Scene Patcher** warning in the game's **Log** window. If the **Log** can't show the warning, the patcher writes it to the Player log. On Windows, the Player log is at `%USERPROFILE%\AppData\LocalLow\Giraffe Lab LLC\Railroader\Player.log`.

For more detail, open **Preferences** and select the **Mods** tab. In the **Scene Patcher** section, turn on **Debug logging**, reproduce the problem, then turn the option off again.

## Report an issue

Follow any instructions in the warning for reporting the issue. If a scene patch file contains an invalid definition, contact the author of the mod that supplied it. The warning may include the author's name and the mod's website. For a patcher fault or a failure with an unknown cause, report the issue through [GitHub Issues](https://github.com/CrankyAnt/RailroaderScenePatcher/issues). Warnings about scene patch files for a different map don't include reporting instructions.

Include the full warning. It names the supplying mod and gives its ID and version when available. It also shows the error, the patcher version, and the game version. If an operation failed, it identifies the operation and any object the patcher found.

In your report, include the map you loaded, your Railroader and patcher versions, your operating system, the other mods you have installed, and the steps to reproduce the issue. If you collected a Player log, attach the relevant part. Remove personal information from any warning or log before sharing it.

## License

This repository records per-file license assignments in [REUSE.toml](REUSE.toml) according to the REUSE specification.

Every tracked file is licensed under the [MIT License](LICENSE.md), free to use, modify, and redistribute. If you copy or build on this project, retain the original copyright and attribution to CrankyAnt as the MIT License requires.

## [Changelog](CHANGELOG.md)
