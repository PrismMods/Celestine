# Loading screen

Approved: owner, 2026-12-11 ("go with 1", "C, minimal", "yes, that looks right", smooth animation between views; design approved with alpha/beta branches shown).
Mockups: `.superpowers/brainstorm/69794-1796997674/content/` (`loading-directions.html` option C, `c-states-v2.html`).

## Intent

Celestine loads every mod in one block on the main thread when the game's splash starts. In the log of 2026-12-11
that froze the splash for about 3.9 s (scnSplash.Start 09.69 → "Loaded 10 of 10 mods" 13.59), then the menu warm-up
froze it again for 0.5 s. The owner wants startup to:

1. show progress,
2. hide the freeze,
3. give ADOFAI a clean look during startup,
4. show the game's own startup steps and loading information.

## Goals

- A full-screen Celestine screen from the splash's first frame until the first scene after the splash has drawn
  (level select, or calibration on a first run), then a fade-out.
- Real progress: mods load one per frame, the screen redraws between them.
- The game's own startup steps (ADOStartup) shown as a finished list with timings.
- Per mod: name, version, load time, and the reason when it is skipped or fails.

## Non-goals

- Live display of ADOStartup's steps: they run in one call before the splash's first frame (see Constraints).
- Skipping or replacing ADOFAI's splash, alpha warning or first-run calibration path.
- Covering Unity's own startup (before the first scene): Celestine cannot draw then.
- Changing mod load order, or what loads.

## Anti-goals

- A mod behaving differently because it now loads across frames, without anyone noticing. Any mod that does must show
  in testing and be called out.
- A screen that hides a failure: problems must be visible without pressing anything.
- A screen that delays a healthy startup: with no problem it fades as soon as the next scene has drawn.

## Constraints (found in the game and the code)

- `ADOStartup.Startup` is `[RuntimeInitializeOnLoadMethod(AfterSceneLoad)]`, runs ~21 steps in one call, and reports
  each through `ADOStartup.StartupLog(object, …)` ("GetPlatform" … "ADOStartup done!"; sub-lines such as
  "Setting platform to Mac." go through it too). Celestine patches Assembly-CSharp at its AssemblyLoad, before this
  runs, so a postfix on `StartupLog` can record each line and a timestamp. `StartupError` reports failures the same way.
- `scnSplash.Start` starts `ShowAlphaWarningCoroutine`, which ends in `scnSplash.GoToMenu()`. `GoToMenu` logs
  "Setup Audio Settings" through StartupLog, then calls `ADOBase.GoToLevelSelect()` or `GoToCalibration(bool)`.
- Mods load today from the first `scnSplash.Start` postfix (`StartupPatches.SplashPostfix` → `Startup.LoadMods`), and
  `NativeLoader.LoadAll` is a per-mod loop over the plan (`Decide` per `Planned`). The UMM and ML hosts are created
  lazily inside the first UMM / ML mod's step (the UMM bridge took ~2 s on its first mod).
- After loading, `LoadMods` writes the report, builds the `ModSession` and creates the menu, whose offscreen warm-up
  (~0.5 s) runs during the splash.
- Styles are IMGUI, built in code: `MenuStyles` (colours Bg #1c1c1c, Text #e6e6e6, Dim #9a9a9a, Acc #4a8cf0,
  Ok #5fb36a, Warn #e0b341, Bad #ef6a50; SUIT font) and the Orbit C mark already drawn in the menu header.

## Approaches considered

1. **One mod per frame behind a full-screen Celestine screen** (chosen). The loop yields between mods; the splash's
   `GoToMenu` waits until loading is done. Real progress; keeps the game's own startup path. Cost: a slow single
   step (the UMM bridge's first mod) still stalls the bar; mods now load with frames between them.
2. Keep one blocking load, cover it with a still screen. Cheapest, but no progress: misses goal 1.
3. Approach 1 plus skipping ADOFAI's splash and alpha warning. Cleanest, but bypasses the game's startup path
   (first-run calibration branch), which Celestine would then own.

## Design (decided)

### Loading across frames

- `LoadMods` becomes a coroutine-style sequence driven from a Celestine MonoBehaviour created at the splash
  (DontDestroyOnLoad): discovery and plan, then one planned mod per frame through the same `Decide` path, then the
  report, session and menu as today. Same order, same results, same log lines.
- A prefix on `scnSplash.GoToMenu` returns false while loading is unfinished and remembers the instance; when loading
  ends, Celestine calls `GoToMenu` on it once. If the splash never asked, nothing is called.

### What is shown (direction C)

1. **Loading.** Centred Orbit C mark, a thin bar under it, one line: "Loading **BetterCalibration** · 5 of 8 mods".
   Top-left, dim: "ADOFAI r150 · Celestine 0.1.0". Bottom: "Tab details". The bar counts game startup as one step and
   each planned mod as one step.
2. **Details (Tab).** The mark shrinks; a list opens under the bar: a GAME section with "Startup · 21 steps · 0.42 s",
   then a MODS · n OF m section, one row per planned mod: status dot (Ok, Warn skipped, Bad failed, Acc now, hollow
   waiting), name, dim version, load time on the right, and the reason under a skipped or failed one in its colour.
   Tab again hides it. The game startup line can expand to its steps (each with its time); it opens on its own if
   StartupError fired.
3. **Done.** Bar full (Ok). Line: "8 mods loaded · **Opening level select**" (or calibration). The screen stays up
   through the scene load and fades out (~0.4 s) once the next scene has drawn a frame.
4. **A problem.** Any mod skipped or failed: details open on their own, the bar turns Warn (Bad if any failed), the
   line reads "7 of 8 mods loaded · 1 skipped", and the screen waits 3 s or until a key, with
   "continuing in 3 s · any key to continue now" at the bottom, before the fade.

### Motion

Opening and closing details animates, not snaps (owner): the mark eases from 64 to 40 px and moves up, the list fades
and slides in as its height grows, ~0.25 s, ease-out; the reverse on close. Other motion: the bar's fill eases to its
new value; the final fade ~0.4 s.

## Calls made after review (Claude's, for the owner to check)

- **Splash and alpha warning.** `ShowAlphaWarningCoroutine` shows its warning only when Steam is up and the branch is
  not one of `GCNS.publicBranches` (beta branches); otherwise it calls `GoToMenu` within a couple of frames, which is
  then held until loading ends. The screen covers the splash either way; on a beta branch the warning text is hidden
  under it, so the screen says so instead (owner): on a non-public branch the top-left line names it, in Warn,
  for example "ADOFAI r150 · beta branch "alpha"" (the branch is `GCS.steamBranchName`; public branches show
  nothing extra). The Done line names the scene only once `GoToMenu` has been called ("Opening level select" or
  "Opening calibration"); until then it reads "Starting ADOFAI".
- **Input.** Game input is blocked while the screen is up (the existing input block), so Tab and the key that ends
  the problem wait never reach the splash or level select. The screen reads its own keys.
- **The problem wait** starts once the next scene has drawn: the scene loads behind the screen, then the 3 s (or a
  key) runs, then the fade. Loading is never delayed by it.
- **A stuck or failing load.** Every step is caught as today; whatever happens, loading ends, the held `GoToMenu` is
  released and the screen moves on. No timeout: a mod that hangs hangs startup today too.
- **No mods, or reloads.** With no mods the screen still covers startup (game startup line, then the next scene) and
  has no problem wait. Reloads from the menu do not show it.
- **Off switch.** A `loadingScreen` setting in Celestine's config, on by default: off restores today's one-block load.
- **StartupLog timing.** The `StartupLog` postfix is installed with the other startup patches at Assembly-CSharp's
  AssemblyLoad, before `RuntimeInitializeOnLoadMethod(AfterSceneLoad)` runs; the plan verifies this first in game.
- **Testing.** The owner checks in game: startup with today's 10 mods (AdofaiTweaks, EnhancedEffectRemover, JALib,
  BetterCalibration, JipperResourcePack, KeyboardChatterBlocker, KeyLimiter, Quartz and the rest), each mod working
  in level select and in play as before, Tab open and close, and a forced problem (a mod made to skip).

## Left to the builder

- How the per-mod loop is split (an iterator over `LoadAll`, or a step method) and where the driving MonoBehaviour
  lives, as long as launch-time behaviour and reloads stay as they are.
- The scene-drawn signal for the fade (for example `SceneManager.sceneLoaded` plus one rendered frame).
- How the 0.5 s menu warm-up fits (behind the screen after the last mod is fine; the line can read "Preparing menu").
- IMGUI drawing details (GUI.depth over the menu, a full-screen background, reuse of MenuStyles' textures and fonts).
- Whether `debugPageRecord`-style timing logs are added for the new steps.
