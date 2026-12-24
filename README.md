# Railroader Scene Patcher

Railroader Scene Patcher is a DLL mod. Use it in Railroader's map editor to move scene objects or repair their track bindings. If a mod you play with requires the patcher, install it alongside that mod.

Author: CrankyAnt

## Download

An official package is still in development. Nexus Mods will be the main download location. Releases will also be available through [GitHub Releases](https://github.com/CrankyAnt/RailroaderScenePatcher/releases).

## What this mod does

Move misplaced signs and bridges or repair broken track bindings on supported scene objects. The patcher saves those changes with your mod and applies them when a player loads the scene target map or a layered map that includes it. Use Railroader's native map editor to change map data such as track and industry spans.

## Compatibility

- **Game version.** The patcher requires Railroader 0.6.3 or later. If Steam's default branch has an earlier version, switch to the Experimental branch. In your Steam Library, right-click Railroader and click **Properties**. Under **Game Versions & Betas**, select **experimental** and wait for Steam to finish downloading the update. See [Railroader's Experimental branch instructions](https://docs.railroadergame.com/experimental/#switching-to-experimental).
- **Platform.** Railroader's [Steam page](https://store.steampowered.com/app/1683150/Railroader/) lists 64-bit Windows. The installation steps below are for Windows.
- **Multiplayer.** The host and each client apply scene changes locally when they load the scene target map or a layered map that includes it. The host and each client must install the required versions of the mod and the patcher and enable DLL mods on their own computer. Multiplayer has been tested with a host and one client. See [how each peer applies changes](https://github.com/CrankyAnt/RailroaderScenePatcher/wiki/Scene-patch-file-v1#application-on-each-peer).

Scene edits have been tested on the base-game map (`rr/bushnell-whittier`, terrain tile set `rr/nc-bryson`) and maps that include it as a map layer. In a play test on Everett, the patcher warned that it was skipping a scene patch file for the base-game map. The Everett map and save stayed intact. Scene edits on maps with other terrain tile sets, including Everett, still need testing.

## Install and enable the patcher

1. Install the mod you want to use and the version of Railroader Scene Patcher it requires. If either comes as a ZIP file, extract it first. Put each mod folder in `Documents\Railroader\Mods`, with `Info.json` directly inside the mod folder. If you changed [Railroader's home directory](https://docs.railroadergame.com/game/home-directory/), use its `Mods` folder.
2. In Railroader, open **Preferences**, select **Features**, and find the **Experimental** section. Turn on **Allow DLL Mods** and confirm the change when prompted. This setting lets Railroader run DLL mods on your computer. Only install DLL mods from authors you trust.
3. Quit and reopen Railroader after installing the files, changing DLL permission, or replacing the patcher's DLL. Railroader needs a full restart to pick up those changes.
4. On the main menu, click **Mods** to open **Manage Mods**. Enable the mod that requires the patcher and click **Apply**. Railroader enables its installed dependency automatically. If the dependency is missing, incompatible, or blocked by DLL permission, check the reason shown in **Manage Mods**.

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

[MIT License](LICENSE.md) · [File license assignments](REUSE.toml)

## [Changelog](CHANGELOG.md)
