# Menu languages Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Show Celestine's menu and loading screen in English, Korean or Simplified Chinese, following the game's language with an override.

**Architecture:** One static table, `MenuText`, keyed by the English text, returns the current language's translation. The menu resolves the language (override, else the game's `RDString.language`) when it builds its styles, and rebuilds styles and cached strings when it changes. Chinese swaps the menu font for a system CJK font.

**Tech Stack:** C# (net472, Mono), Unity IMGUI, NUnit.

**Spec:** `docs/superpowers/specs/2026-12-12-menu-languages-design.md`

## Global Constraints

- Strings translated: what the menu and the loading screen draw. Not translated: log lines, loader error reasons, mods' text, the game's startup step lines, key names ("Ctrl + F10").
- Languages: `MenuLang.En`, `MenuLang.Ko`, `MenuLang.Zh`. Game language → menu: `SystemLanguage.Korean` (23) → Ko; `ChineseSimplified` (40) and `Chinese` (6) → Zh; anything else, or unreadable → En.
- Setting: `[Slider("Language", 0, 3, 1)] public int language` in `CelestineSettings`; 0 game language, 1 English, 2 한국어, 3 简体中文.
- The Chinese option's label is `简体中文*`; its tooltip (shown in the menu's footer) is `机器翻译 · Machine translated`.
- Chinese font: `Font.CreateDynamicFontFromOSFont(new[] { "PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC" }, 16)`; English and Korean keep SUIT.
- No Claude attribution in commits. Commit by explicit path.

## Review Focus

- A translation with a missing or extra `{0}` placeholder: `string.Format` throws inside OnGUI. Pinned by the table test.
- The game's language changes while the menu is open: the menu follows at the next open or style rebuild, not mid-frame.
- Korean or Chinese labels wider than English in fixed-width cells (160 px labels, 220 px key button): text clips, not overflows.
- The loading screen runs before the menu: it resolves the language itself.
- A key looked up that the table lacks: shows English, never throws.

---

### Task 1: MenuText table

**Files:** Create `src/Celestine.Core/Menu/MenuText.cs`; test `tests/Celestine.Tests/MenuTextTests.cs`.

**Produces:** `enum MenuLang { En, Ko, Zh }`; `static class MenuText` with `MenuLang Current { get; set; }`, `string T(string en)`, `string T(string en, params object[] args)` (format with the invariant culture), `MenuLang FromGame(int systemLanguage)`, `MenuLang Resolve(int setting, int? gameLanguage)`, `IReadOnlyDictionary<string, (string Ko, string Zh)> Table`, `MenuLang? GameLanguage()` (reflection on `RDString.language`, null when unreadable).

- [ ] Tests first: every `Table` entry has non-empty Ko and Zh; each translation's set of `{n}` placeholders equals the English key's; `T` of an unknown key returns it unchanged in every language; `FromGame(23)` Ko, `(40)` and `(6)` Zh, `(10)` En; `Resolve(0, 23)` Ko, `Resolve(1, 23)` En, `Resolve(3, null)` Zh, `Resolve(0, null)` En.
- [ ] Watch them fail, implement, watch them pass; commit.

### Task 2: Translate the menu and loading screen

**Files:** `MenuBehaviour.cs`, `MenuModel.cs` (summary counts), `MenuReload.cs`, `LoadingProgress.cs`, `LoadingScreen.cs`; the table in `MenuText.cs`.

- [ ] Route every drawn string in the Global Constraints' scope through `MenuText.T`; add each to the table with Korean and Chinese.
- [ ] Existing tests that assert English text set `MenuText.Current = MenuLang.En` first (a `[SetUp]`), and still pass.
- [ ] Build: suite green; commit.

### Task 3: Language setting, switching and the Chinese font

**Files:** `MenuBehaviour.cs` (setting, Settings row, resolve and rebuild), `MenuStyles.cs` (`UseLanguage(MenuLang)`), `LoadingScreen.cs` (resolve before building styles).

- [ ] Settings row "Language" below "Menu size", same toggle-button pattern: Game language, English, 한국어, 简体中文\* (tooltip per Global Constraints). A pick saves at once.
- [ ] The menu resolves the language each time it builds styles and on each open; a change sets `MenuText.Current`, calls `MenuStyles.UseLanguage`, destroys the styles and rebuilds the cached strings (`_hint`, `_summary`, `_versions`, `_counts`, cached `GUIContent`s).
- [ ] `UseLanguage(Zh)` makes the OS font once and uses it for regular and bold; other languages restore SUIT. A null OS font logs a warning and keeps SUIT.
- [ ] Build: suite green; commit.

### Task 4: In-game check

- [ ] Deploy and launch: 3 PASS lines. Owner checks: each language's menu and loading screen, the asterisk tooltip, Chinese renders, no clipped labels; reviews the Korean list sent as a file.
