# Celestine

Celestine is a mod loader for A Dance of Fire and Ice (ADOFAI). It loads Unity Mod Manager (UMM), MelonLoader and Celestine mods side by side from the game's `Mods/` folder, and has its own in-game menu (Ctrl + F10).

**Documentation: [prismmods.github.io/celestine/docs/celestine](https://prismmods.github.io/celestine/docs/celestine/)**. See also the [loader comparison](https://github.com/PrismMods/CelestineClient#loader-comparison).

## Supported Versions

- ADOFAI version 3 on macOS 12 or later (Apple Silicon and Intel) and Linux x64. Tested on Apple Silicon and Arch Linux.
- ADOFAI **1.16.0 r88** and **2.9.8 r136** on macOS. This support is experimental: use a separate instance, and expect that mods which need newer game APIs or Unity assets may fail to load.
- Windows support is in progress.

## Install

The recommended method is [Celestine Client](https://prismmods.github.io/celestine/docs/loaders/#install-a-mod-loader), which also keeps Celestine up to date. You can also [install from a terminal](https://prismmods.github.io/celestine/docs/celestine/#install-from-a-terminal).

To install Celestine manually:

1. Uninstall any other mod loader.
2. Quit the game and Steam.
3. Download `celestine-macos.zip` (macOS) or `celestine-linux.tar.gz` (Linux) from the [latest release](https://github.com/PrismMods/Celestine/releases/latest).
4. Extract its contents into the game folder, next to `ADanceOfFireAndIce.app` (macOS) or the `ADanceOfFireAndIce` program (Linux).
5. In Steam, right-click the game and choose **Properties**.
6. Set the launch options to `"<game folder>/run.sh" %command%`.
7. Put mods in the game's `Mods/` folder.

To remove Celestine, see [Remove Celestine](https://prismmods.github.io/celestine/docs/celestine/#remove-celestine). The `uninstall.sh` script in the latest release also removes it, and keeps your mods and their settings.

## Build from Source

| Command | Purpose |
|---|---|
| `./build.sh` | Builds and runs the tests. |
| `./pack.sh macos` or `./pack.sh linux` | Packages a release. |
| `tests/install_test.sh`, `tests/pack_test.sh` (macOS), `tests/pack_test_linux.sh` (Linux) | Checks the package. |

## Notes

- **Unofficial project.** Celestine is not made by or affiliated with 7th Beat Games.
- **Stability.** Mods and mod loaders may crash the game or make it unstable. After a game update, uninstall the mod loader and reinstall it once your mods support the new version.
- **Major AI use.** AI tools wrote much of this project's code, text and graphics. People direct, review and test the work.

Third-party components are listed in [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md).
