# Menu languages: Korean and Simplified Chinese — design

Approved by the owner on 2026-12-12 (short design, small change).

## Why

NeoUMM's interface comes in English, Korean and Simplified Chinese; Celestine's menu is English only, while most popular ADOFAI mods are Korean. Showing the menu and loading screen in the player's language is the cheapest way to make Celestine the better choice for the largest part of the community.

## Goals

- The menu and the loading screen in English, Korean and Simplified Chinese.
- The language follows ADOFAI's own language setting (`RDString.language`) by default; the Settings page can override it: Game language, English, 한국어, 简体中文\*.
- Korean is checked by the owner (native speaker). Chinese is machine translated: 简体中文 carries an asterisk, and hovering it shows "Machine translated" in Chinese and English.
- Chinese text renders: SUIT has no Chinese characters.

## Non-goals

- Mods' own text, the game's startup step lines in the loading screen's details, log lines, and loader error reasons (they are also written to the log, which stays English).
- Other game languages: they fall back to English. Traditional Chinese included.
- Translation files for outside contributors: later, when someone offers.

## Approaches

1. **Strings in one table in the code, keyed by the English text** (chosen). A lookup returns the translation or the English text; a test fails when a key lacks a Korean or Chinese entry or a translation's `{0}` placeholders differ from the English. The owner edits Korean in the table directly.
2. Translation files shipped next to the loader (JSON per language). Lets others contribute without building, but adds loading, a missing-file path and a format; not needed while the owner is the only reviewer.
3. Unity's Localization package: not available to a mod injected into a shipped game.

## Chinese font

When the menu's language is Chinese, the menu draws with a system font made by `Font.CreateDynamicFontFromOSFont` over PingFang SC (macOS), Microsoft YaHei (Windows) and Noto Sans CJK SC (Linux); English and Korean keep SUIT. Builder's call (owner's design said "check whether Unity falls back first"): use the system font always for Chinese, since an explicit font is deterministic and the check would only decide whether to skip it. Shipping Noto Sans SC (~10 MB) was rejected for size.

## Left to the builder

- Where the lookup lives and its name; how the menu notices a language change (the game's or the override).
- Exact Korean and Chinese wording (Korean then reviewed by the owner).
