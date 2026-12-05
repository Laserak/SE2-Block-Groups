# SE2BlockGroups

A local Space Engineers 2 prototype that adds a **Player Custom Groups** category to Build > Blocks. Create named groups containing individual blocks, tools, smart tools, or blueprints. A group's type is set by its first item; different item types cannot be mixed.

## Before you run it

This plugin is code that runs inside Space Engineers 2 with the same access to your PC as any program you start. It is an unsigned prototype. Only build or run it if you trust its source, and test with a copy of your world.

Groups are stored locally in `%APPDATA%\SpaceEngineers2\BlockGroups\groups.json`, shared across worlds. They do not modify world saves.

## Build and run from source

Requires .NET 9 SDK and the retail Steam version of Space Engineers 2. From this folder, run `.\run-game.ps1`. The script locates the Steam game, builds, deploys, and launches the plugin. To build and deploy without launching, run `.\run-game.ps1 -NoLaunch`; the script prints the Steam Launch Options argument.

Then open a copied world, press **G**, and choose **Build > Blocks > Player Custom Groups**.

## Install from a package

Run `.\tools\launch.cmd` from an extracted release package. It locates the Steam installation and starts the game with the plugin. You can also load a built DLL through Steam Launch Options with `-plugins:"<full path to SE2BlockGroups.dll>"`.

## Use

- Select the center **+** tile in Player Custom Groups to create a group.
- In the regular block catalog, right-click a single block or tool, then choose **Add to custom group** and a destination group.
- For a built-in block group, right-click it, choose **Add an individual block from…**, then pick a block and destination group.
- In the blueprint catalog, right-click a blueprint and choose its destination group.
- Right-click a custom group tile to open, rename, or delete the group. Deletion asks for confirmation.
- While viewing a group's members, right-click a member to remove it. Drag one member onto another to swap their positions.
- Drag a custom group to the hotbar. Mouse wheel cycles block, tool, and blueprint group members.

## Turn off

Close the game and start Space Engineers 2 normally from Steam. If you added a `-plugins:` argument to Steam Launch Options, remove it. Group data remains in the local plugin data file and is not used when the plugin is off.

## Compatibility and limits

- Built against Space Engineers 2 Steam build 4.0.0.3169. Game updates may break compatibility.
- Prototype behavior is intended for single-player testing. Test using a copy of your world.
- The plugin is not published; this package is for local testing and sharing only.

## Logs

- Plugin: `%APPDATA%\SpaceEngineers2\BlockGroups\`
- Game: `%APPDATA%\SpaceEngineers2\Temp\Logs\`

## Package

Run `.\package.ps1 -Version <version>` to create a distributable zip in `dist\`.

## Third-party software

Uses Harmony (`0Harmony.dll`), MIT licensed. See `0Harmony-LICENSE.txt`.
