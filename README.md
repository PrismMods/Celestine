# Celestine

Celestine is a mod loader for A Dance of Fire and Ice (ADOFAI). It loads Unity Mod Manager (UMM), MelonLoader and
Celestine mods side by side from the game's `Mods/` folder.

On macOS, ADOFAI **1.16.0 r88** and **2.9.8 r136** have experimental support.
Use a separate instance for older releases. Mods that require newer game APIs or Unity assets may fail to load.
For example, Unity 2021 in 1.16.0 cannot read the asset bundle supplied by RainingKeys 0.5.1.

## Features

| Feature | Description |
|---|---|
| UMM mods | Loaded as UMM loads them, including mods built on JALib. |
| MelonLoader mods | Loaded from the same `Mods/` folder as UMM mods. |
| In-game menu | Opened with Ctrl + F10. Lists every mod with its settings in a single movable, resizable window. Available in English, Korean and Simplified Chinese, following the game's language. |
| Enabling and disabling mods | Takes effect immediately when the mod supports it, and otherwise at the next launch, which the menu's Restart button starts. Required mods are enabled together with the mods that depend on them, and dependent mods are disabled together with the mods they require. |
| Reloading mods | Loads a mod's updated files without restarting the game, for mods that support reloading. |
| Load order | Each mod loads after the mods it requires. |
| Diagnostics | Identifies the mod that was starting when the game crashed, and explains why a mod failed to load, for example a game member that the installed game version lacks. |
| Update information | Indicates mods with a newer release and mods that do not fit the installed game version, using data from [Celestine Client](https://github.com/PrismMods/CelestineClient). |
| Loading screen | Shows loading progress for each mod while the game starts. |
| Workshop levels without Steam | See [Playing without Steam](#playing-without-steam). |
| Platforms | macOS 12 or later, on Apple Silicon and Intel, and Linux x64. Tested on Apple Silicon and on Arch Linux so far. Windows support is in progress. |

## Installation

The simplest way is [Celestine Client](https://github.com/PrismMods/CelestineClient), which installs and updates
Celestine and manages your mods.

To install or update it from a terminal, uninstall any other mod loader, quit the game and run:

```bash
curl -fsSL https://github.com/PrismMods/Celestine/releases/latest/download/install.sh | bash
```

Then paste the launch options it shows into the game's Properties in Steam. `uninstall.sh`, at the same address, removes
Celestine and keeps your mods and their settings. If the game isn't in Steam's default folder, add its folder:
`… | bash -s -- "<game folder>"`.

To install it by hand:

1. Quit the game and Steam, and uninstall any other mod loader.
2. Download `celestine-macos.zip` (macOS) or `celestine-linux.tar.gz` (Linux) from the
   [latest release](https://github.com/PrismMods/Celestine/releases/latest) and extract its contents into the game's
   folder, next to `ADanceOfFireAndIce.app` on macOS or the `ADanceOfFireAndIce` program on Linux.
3. In Steam, open the game's Properties and set the launch options to `"<game folder>/run.sh" %command%`.
4. Put mods in the game's `Mods/` folder.

To uninstall it, clear the launch options and delete `celestine/`, `run.sh`, `libdoorstop.dylib` and
`Play without Steam.command` (on Linux: `libdoorstop.so` and `Play without Steam.sh`) from the game's folder.

## Comparison with other loaders

| | Celestine | MelonLoader | Unity Mod Manager | BepInEx 5 | NeoUMM |
|---|:-:|:-:|:-:|:-:|:-:|
| Available to download | ✓ | ✓ | ✓ | ✓ | ✓ |
| Works with other Unity games | X | ✓ | ✓ | ✓ | ✓ |
| Loads UMM mods | ✓ | Plugin | ✓ | Plugin | ✓ |
| Loads MelonLoader mods | ✓ | ✓ | X | Plugin | ✓ |
| Loads BepInEx plugins | X | X | X | ✓ | ✓ |
| In-game mod menu | ✓ | Plugin | ✓ | Plugin | ✓ |
| Turn mods on or off in game | ✓ | X | ✓ | X | ✓ |
| Reload mods without restarting | ✓ | ? | ✓ | Plugin | ✓ |
| Shows mod updates in game | ✓ | ? | ✓ | ? | ✓ |
| Install mods in game | X | X | X | X | ✓ |
| Error tracing and recommended actions | ✓ | ? | X | ? | X |
| Restart the game from the menu | ✓ | X | X | X | X |
| Workshop levels without Steam | ✓ | X | X | X | X |
| Native on Apple Silicon | ✓ | Next version | 0.34.0 or later | 5.4.23.6 or later | ✓ |

- X: not supported. ?: unconfirmed.
- Plugin: needs a separate plugin. Some are old: the one that loads UMM mods in BepInEx is from 2019, and the one for MelonLoader mods supports MelonLoader 0.5.7.
- Reloading only works for mods that allow it.
- MelonLoader 0.7.3 has no Apple Silicon build. Its changelog lists support for 0.7.4.
- NeoUMM's menu lists BepInEx plugins without their settings.

Checked in December 2026 against each project's code, releases and documentation.

## Playing without Steam

When Steam is closed, Workshop levels that Steam has already downloaded remain available on ADOFAI 3.4.0 and later.
Downloading new levels, updating levels and unsubscribing require Steam.

Open **Play without Steam** in the game's folder. Opening the game directly starts it without Celestine. On macOS, a
Terminal window opens briefly and closes once the game has started. To use asynchronous input, allow
**ADanceOfFireAndIce** under System Settings > Privacy & Security > Input Monitoring, even if it already works through
Steam, then restart the game. On Linux, run `Play without Steam.sh`.

## Building

Build and run the tests with `./build.sh`, and package with `./pack.sh macos` or `./pack.sh linux`; `tests/install_test.sh`
and `tests/pack_test.sh` (macOS) or `tests/pack_test_linux.sh` (Linux) check the package. Third-party components are
listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).

## Notes

- **Unofficial project.** Celestine is not made by or affiliated with 7th Beat Games.
- **Stability.** Mods and mod loaders may crash the game or make it unstable. After a game update, uninstall the mod
  loader and reinstall it once your mods support the new version.
- **Major AI use.** AI tools wrote much of this project's code, text and graphics. People direct, review and test the
  work.
