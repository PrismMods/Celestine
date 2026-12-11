# In-game check

Setup: `tools/ingame.sh test` (or `test x64` for Rosetta) builds, packs, installs Celestine and the sample into the game, points Steam's launch option at it, launches, and runs the automatic checks; `tools/ingame.sh restore` puts the launch option, the game's own `libdoorstop.dylib` and the `Mods` folder back. The rows below are the manual part.

By hand instead: build, `./pack.sh macos`, `samples/pack-sample.sh`; unpack `dist/celestine-macos.zip` into the game folder and copy `dist/mods/SampleMod` into the game's `Mods` folder. Before unzipping, back up the game-root `libdoorstop.dylib`, which may be MelonLoader's. With Steam closed, set the launch option to `"<game>/run.sh" %command%`. Afterwards, restore the launch option and the backed-up `libdoorstop.dylib`, and remove `celestine/`, `run.sh` and `Mods/SampleMod`.

Paths below are relative to the game folder. LOG is `celestine/Logs/latest.log`, SET is `celestine/Settings/sample.json`, REPORT is `celestine/load-report.json`.

Result column: write `pass` or `fail`, then the measured value or a short note (for example `pass, 11.9 s` or `fail, menu did not open`).

Run the rows in order within one launch unless a row says "restart". Defaults of the sample: toggle true, count 3, key F6, mode B, greeting "hello", tint cyan. The sample logs its settings values once at load: `sample: settings enabledFeature=... count=... key=... mode=... greeting=... tint=...`.

| # | Procedure | Expected observation | Result |
|---|-----------|----------------------|--------|
| 1 | Launch the game natively (arm64). Open REPORT. | Sample Mod (`sample`) has state `loaded`. | pass, `sample` `loaded` |
| 2 | In REPORT, find the owner's ML and UMM mods. | Each has state `unsupported`. | not exercised: `Mods/` held no ML or UMM mods on this install. The owner's 7 UMM mods live in `UMMMods/` (run by ML's UMMBridge), which discovery does not scan, so REPORT listed only `sample` |
| 3 | Search LOG for `patching backend`. | A line `Loaded N of M mods; patching backend: arm64-jit`. | pass, `Loaded 1 of 1 mods; patching backend: arm64-jit (9.16 s after process start)` |
| 4 | Open any level once (or the level-select scene: `scrController.Awake` fires on entering either). Search LOG. | A line `sample: scrController.Awake` appears. | pass, logged on the first scene and on each later scene load |
| 5 | Press Ctrl+F10 in game. | The Celestine menu opens, listing Sample Mod. | pass, lists Sample Mod 0.1.0 `loaded` with all six controls and the custom section |
| 6 | Toggle "Enabled feature": expect true, set it to false. Restart the game; check SET and the `sample: settings` line in LOG. | SET has `enabledFeature` false and the LOG line shows `enabledFeature=False`. | pass, SET `false`, LOG `enabledFeature=False` |
| 7 | Slider "Count": expect 3, set it to 7. Restart; check SET and LOG. | SET has `count` 7 and LOG shows `count=7`. | pass, SET `7`, LOG `count=7` |
| 8 | Keybind "Key": expect F6, click it and press F7. Restart; check SET and LOG. | SET has `key` "F7" and LOG shows `key=F7`. | pass, SET `"F7"`, LOG `key=F7` |
| 9 | Dropdown "Mode": expect B, choose C. Restart; check SET and LOG. | SET has `mode` "C" and LOG shows `mode=C`. | pass, SET `"C"`, LOG `mode=C` |
| 10 | Text "Greeting": expect "hello", change it to `hi there`. Restart; check SET and LOG. | SET has `greeting` "hi there" and LOG shows `greeting=hi there`. | pass, SET `"hi there"`, LOG `greeting=hi there` |
| 11 | Color "Tint": expect cyan, set alpha to 0.5. Restart; check SET and LOG. | SET has `tint` near `#00FFFF80` (alpha about 0x80) and LOG shows the same color as `tint=RGBA(0.000, 1.000, 1.000, 0.5xx)`. | pass, SET `#00FFFF7E` (slider dragged by hand), LOG `RGBA(0.000, 1.000, 1.000, 0.494)` |
| 12 | In the menu, click Sample Mod's circle (its on/off control) to turn it off. Load a level. Search LOG for new `sample: scrController.Awake` lines. | No new `sample: scrController.Awake` line for that level load. | pass, level 1-X loaded with the mod off and logged nothing; the same level logged one line with it on (row 13) |
| 13 | Switch Sample Mod's on/off control back on (same session). Load a level. | `sample: scrController.Awake` is logged exactly once for that load, not twice. | pass, one line for the level 1-X load |
| 14 | Switch Sample Mod off in the menu, then quit the game. Relaunch and open any level. | The session toggle is not persisted: REPORT says `loaded`, the menu shows Sample Mod on, and `sample: scrController.Awake` is logged. | pass, REPORT `loaded`, menu shows "Enabled (this session)", Awake logged |
| 15 | Startup time. Launch natively with no menu use. In LOG, read `first scrController.Awake` (written by the loader's startup patch, with the elapsed time since process start). | Record the seconds. Compare with the arm64 no-mod spike baseline, 10.46 s from process start to the first `scrController.Awake` (`docs/spike-findings.md`). Pass if at most 1 s above it (11.46 s). Note: the ML figure of 12.87 s is measured differently (ML's log span, five UMM mods), so it is not a pass line. The same-mods comparison moves to Phase 2. | pass, 10.00 s (first launch), 8.56 s (second launch) |
| 16 | Search the game's Player.log (`~/Library/Logs/7th Beat Games/A Dance of Fire and Ice/Player.log`; if absent, the `Player.log` under `~/Library/Logs/`) for `Getting control`, after opening and closing the menu. | No "Getting control N's position" errors. | pass, none in any of the three launches |
| 17 | Open the menu (Ctrl+F10). Click the sample's Keybind button to start a capture. Press Ctrl+F10. | The menu closes; the key is still F7 (or whatever it was before); SET is unchanged. | pass, menu closed, key still F7, SET byte-identical |
| 18 | Repeat rows 1, 3, 4 and 5 from a Rosetta (x64) launch. This needs a Rosetta launch: the controller supplies the launcher at check time. | Same results as the arm64 launch, except that row 3 names backend `stock`; the first LOG line says `started by Doorstop` and names `X64` as the process architecture. | pass, `X64`, `Loaded 1 of 1 mods; patching backend: stock`, `sample` `loaded`, Awake logged (first Awake 13.79 s), menu opens |

Rows 19-21 were added after the 2026-12-10 run and have not been run.

| # | Procedure | Expected observation | Result |
|---|-----------|----------------------|--------|
| 19 | Open the menu. In the sample's Dropdown "Mode", choose C, then B. | The chosen option is outlined in the accent blue and the other two in grey. | |
| 20 | Open the menu and change any sample setting (for example the Count slider). Release the mouse, then search LOG for `sample: settings changed`. | The line appears once for that change, after the change is saved. | |
| 21 | Quit the game (menu or Cmd+Q) and search LOG. | A line `sample: unload` appears. | |

### Mod pages

Needs JipperResourcePack (JRP), AdofaiTweaks (AT) and JALib in `Mods/`. JRP's settings file is `Mods/JipperResourcePack/Settings.json`.

| # | Procedure | Expected observation | Result |
|---|-----------|----------------------|--------|
| 22 | Open the menu and look at the mod list. | Rows show name and status text, no on/off dots. | pass |
| 23 | Open a mod's pane and click the header switch off, then on again. | The mod turns off ("Off") and back on; the switch stays under the pointer for the second click. | pass (the switch moved sideways when the status width changed; fixed in a5bd575, rechecked 2026-12-11: steady) |
| 24 | Open JRP. | The root shows one row per section (switch, bold title, `›`), the size slider, the 판정 타이밍 범위 row and 크레딧; no section bodies. | pass |
| 25 | Click the BPM row's empty area, then the mod's name in the path bar. | The BPM page opens with "JipperResourcePack › BPM" as the title and the header row first; the name goes back to the root. | pass |
| 26 | On the BPM page, click the `▸` chevrons (BPM 색, then 0%). | Each opens inline and shows `▾`. | pass |
| 27 | With 0% open, look at the colour editor. | Celestine's colour control (R G B A sliders, swatch, hex) replaces JRP's Hex/R/G/B/A rows. | pass |
| 28 | Drag G, then compare JRP's Settings.json with a copy taken before. | Only the colour's `g` changed. | pass |
| 29 | Type the previous hex into Celestine's hex field. | The colour returns to it. | pass |
| 30 | Type in BPM's max BPM field, then compare Settings.json. | Only `BpmColorMax` changed, and the field kept focus while typing. | pass |
| 31 | Click JRP's 색상 초기화 under the colour. | The colour resets and Celestine's control follows. | pass |
| 32 | Open AT with every tweak off. | No sections but header rows, so the page is a root of plain rows (Celestine switch + title, no `›`); the path bar shows only the name. Changed by 1b5a839. | pending owner check |
| 33 | Turn one AT tweak on. | It becomes a section row a frame later, and its page opens from the row. | pass |
| 34 | On an AT colour tweak page (Planet Color, Red Planet on), drag one channel of Body or Tail. | Celestine's colour control replaces each of AT's Body and Tail editors; a drag changes only that channel. | pass |
| 35 | Open JALib. | No sections: the fallback page, drawn as before and restyled. | pass (toggles overlapped and text shrank after visiting AT; fixed in a5bd575, rechecked 2026-12-11: per-mod skin OK, pills don't overlap) |
| 36 | After rows 22-35, search Player.log and LOG for GUILayout errors (`Getting control`, `GUILayout`, `ArgumentException`). | None. | pass |
| 37 | Open JRP's 폰트 page. | The font list fills the page down to the pane's bottom, with no gap and no overshoot. | pending owner check |
| 38 | Look at the font list's rows. | Flat list rows, not buttons. | pending owner check |
| 39 | Scroll the font list with the mouse wheel, then look at its scrollbar. | The wheel scrolls it; the bar is styled (dim thumb, no arrow buttons). | pending owner check |
| 40 | On the BPM page, click a chevron row's empty area (not the `▸`). | The foldout opens or closes, as clicking the `▸` does. | pending owner check |
| 41 | On a root, look at a header toggle that opens no page (JRP's 판정 타이밍 범위, an AT tweak that is off). | Celestine's switch, and it turns the setting on and off. | pending owner check |
| 42 | Look at the last row before other content on a page. | A hairline under it, as between rows. | pending owner check |
| 43 | Open a mod's pane and look at the header's status text ("On"/"Off") beside the switch. | It sits left in its fixed width, right by the switch, for every status. | pending owner check |

### MelonLoader layer (Phase 3, Task 9)

Not run yet. Needs the owner's approval before each launch. Run with `tools/ingame.sh deploy --mods <ML mod .dll files>`.

| # | Procedure | Expected observation | Result |
|---|-----------|----------------------|--------|
| 44 | Deploy the Quartz ML build (`tools/ingame.sh deploy --mods <Quartz.dll>`), launch natively (arm64), run `tools/ingame.sh check`. Open REPORT. | The check passes; Quartz has state `loaded`; `celestine/` holds `MelonLoader.dll` and `Tomlet.dll`. | pending |
| 45 | Load a level with Quartz loaded. | Quartz's overlay draws. | pending |
| 46 | Open the menu (Ctrl+F10) and open Quartz's page. | Quartz's MelonPreferences entries show in the menu and edits are saved to `UserData/MelonPreferences.cfg`. | pending |
| 47 | Change a visible behaviour in the sample native mod, rebuild, press Reload on it. | The new behaviour runs and the old one doesn't. | pending |
| 48 | Same for a UMM mod with `[EnableReloading]`. | The new behaviour runs and the old one doesn't; the reloaded copy gets `OnShowGUI` (its page draws). | pending |
| 49 | Same for an ML mod (Quartz ML, or the fixture Melon). | The new behaviour runs and the old one doesn't. Also confirms Task 2's result on the game's Mono. | pending |
| 50 | Repeat rows 44-49 from a Rosetta (x64) launch: `tools/ingame.sh launch x64`. | Same results as arm64, except patching backend `stock`. | pending |
| 51 | Open the menu with an ML mod loaded and look at the Reload button and its reason line. | The button's layout is right; it is greyed out where Reload isn't possible, with the reason on a line beside it. | pending |
| 52 | Launch with at least one ML mod and search LOG. | `MelonRunner` is created at the first Melon, not before. | pending |
| 53 | Start coroutines from an ML mod's `OnInitializeMelon` (and `OnApplicationStart`) and log from them. | Queued coroutines start after all mods have initialised. | pending |
| 54 | Log from an ML mod's `OnLateInitializeMelon`. | It runs on the first frame. | pending |
| 55 | Load an ML mod with no `OnGUI` override, then one with an override. | No `MelonGuiRunner` exists without an overrider; it is added at the first overrider. | pending |
| 56 | Save a preference from an ML mod for the first time in a session and search LOG. | `Tomlet.dll` resolves at the first preference save (no load error before or at it). | pending |
| 57 | Catalog sweep: deploy the ML catalog mods in batches (Quartz, EnhancedEffectRemover, adofai-renderer, adofai_yt_dlp, antichatter, overlayer, iridium, jea, litematica, v3chartcompat). Read REPORT after each batch. | Each mod is `loaded`. For any that isn't, record the cause and the fix commit, or the owner's ruling, in the Result column. | pending |

Catalog sweep results (row 57), one per mod: state in REPORT, then cause and fix commit if not `loaded`.

| Mod | State | Note |
|-----|-------|------|
| Quartz | pending | |
| EnhancedEffectRemover | pending | |
| adofai-renderer | pending | |
| adofai_yt_dlp | pending | |
| antichatter | pending | |
| overlayer | pending | |
| iridium | pending | |
| jea | pending | |
| litematica | pending | |
| v3chartcompat | pending | |

## Run of 2026-12-10

Celestine 0.1.0 at 6ee62c0 on an Apple Silicon Mac (macOS, Darwin 24.6), ADOFAI 3.4.0 (Unity 6000.3.25f1), launched through Steam with `run.sh` as the launch option. There were two arm64 launches and one Rosetta launch. The Rosetta launch used a throwaway copy of `run.sh` with `archpreference="x86_64"`, which is not shipped.

Seen during the run, not covered by a row:

- The Mode dropdown does not mark the chosen option. A, B and C look the same whether B or C is selected.
- Input given to the menu also reaches the game. Typing `hi there` into Greeting while the level editor was open started editor playback, probably from the space.
- Player.log has one `NullReferenceException` in `PlayerSelect.Choose`, called from `PauseMenu.Update`, after scripted clicks on the pause menu. The stack is all game code with no loader frames.
- Player.log has `Mods detected! Disabling exception capturing`. The game sees Celestine as a mod.

## Run of 2026-12-11 (mod pages, rows 22-36)

Celestine at 84bd28d, same machine and game. Rows 23 and 35 found three issues, fixed in a5bd575 and rechecked in-game the same day (per-mod skin OK, pills don't overlap, header switch steady):
- AT's changes to GUI.skin leaked into other mods' pages (now one skin per mod);
- pill toggles overlapped under a small font (the toggle is now exactly the pill's height);
- the header switch moved when the status text changed width (the status has one width now).

Seen during the run, not Celestine:
- AT 2.9.3's Planet Color and Planet Opacity patches fail on ADOFAI 3.4.0.
- The root page writes AT's `IsExpanded=false`: it closes every top-level arrow by design (spec "What each page shows").
