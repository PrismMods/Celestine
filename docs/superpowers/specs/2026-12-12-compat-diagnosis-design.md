# Compatibility diagnosis — design

Status: draft for owner approval (2026-12-12); builder check done. Branch: runtime-mods (builds on runtime on/off).

## Intent

A player whose mod breaks the game should not have to read Player.log. When a mod crashes the game, fails to load,
floods errors, or breaks the UI, Celestine tells the player **which mod**, **what went wrong in plain words**, and
**what to do**: turn it off, or update it. The person reading is a player, not a mod author.

Why now: the runtime on/off work made "turn it off" a single click, so a diagnosis can end in an action. The last
session showed the gap: a patch on `scrHitErrorMeter.UpdateLayout` read a field the game no longer has
(`straightMeter`) and threw ~9,000 errors in 45 s, visible only in Player.log, attributed to nobody.

## Goals

- Name the mod behind an error, from the error's stack trace, while the game runs.
- Say what kind of problem it is, in player words, with one suggested action.
- Ask, don't act (owner's choice "B"): an in-game notice "‹Mod› is causing errors" with **Turn off**, **Ignore**
  (this session) and **Don't ask again** (this mod, until re-enabled on its page).
- A crash while a mod was loading or starting can't happen twice in a row: the next launch starts with that mod off
  and says so.
- Load failures (the red rows today) get the same plain-words reason and action instead of raw exception text.
- The details (exception, patched method, stack) stay available behind a fold for anyone who wants them.

## Non-goals

- Fixing or patching around broken mods; swallowing their exceptions (approach 3, rejected).
- Attributing a native crash that happens during play (not during a mod's load/start). v1 only knows "the game
  died while ‹mod› was starting".
- Checking for updates or downloading them (that is Celestine Client's job, project 3). "Update" here means: say the mod needs
  a newer version and, when its manifest has a link (UMM `HomePage`, Melon `DownloadLink`), open it.
- Reports for mod authors (export, upload).

## Anti-goals (a failure even if it works)

- A notice blaming the wrong mod. When attribution is unsure, say less, not wrong.
- Notices that nag: one per mod per session at most; never for a mod the player muted.
- The listener itself slowing the game during an error flood.
- Turning a mod off without the player knowing (the crash guard always says what it did and offers to turn it back on).

## Approaches considered

1. **Live log listener (chosen).** Hook Unity's log callback; for each exception, read the stack trace and attribute
   it — a frame in a mod's own assembly names that mod; a frame in a patched game method
   (`(wrapper dynamic-method) T.DMD<T::M>`) names the mods whose patches are on that method, from Harmony's patch
   info (what `PatchOwners` already scans). Classify by exception type. Threshold → notice. Crash guard via a
   "starting" marker file. Cheap, sees everything Unity logs, works during play.
2. Read Player.log at next launch. Simpler, but no notice during play — the player sits through the broken session.
3. Wrap every patch and mod callback in a catcher (finalizers). Catches at the source, but swallowing changes game
   behaviour, costs on every patched call, and misses errors in a mod's own MonoBehaviours.

## Design (decided)

### Capture
- `Application.logMessageReceivedThreaded`, exceptions and errors only. Off the main thread it only enqueues; the
  main thread drains the queue once per frame.
- Flood-safe: dedupe by (condition, first stack line) before any parsing; a repeat only bumps a count. Parsing work is
  bounded per frame.

### Attribution (in order; first match wins, several mods can share a patched method)
1. A stack frame whose method belongs to a mod's assembly (any copy, including reload `.r<N>` copies) → that mod.
2. A `DMD<Type::Method>` frame → the patched original; owners = assemblies declaring a prefix/postfix/transpiler/
   finalizer/IL manipulator on it (HarmonyX and the 0Harmony_UMM side), mapped to mods.
3. Errors logged through a mod's own logger (UMM ModEntry.Logger, MelonLogger instance, native ILog) → that mod.
4. Nothing matches → unattributed: recorded, never shown as a notice.
- Celestine's own frames don't count as a culprit (a mod error passing through Celestine's callback relay is the mod's).

### Kinds and player wording (EN, KO, ZH via MenuText)
- `MissingFieldException`, `MissingMethodException`, `TypeLoadException`, `EntryPointNotFound`-style binding errors →
  **"Made for a different game version"** — action: *Update* (link if known) or *Turn off*. Detail names the missing
  member, e.g. `scrHitErrorMeter.straightMeter`.
- `FileNotFoundException`/`ReflectionTypeLoadException` naming an assembly → **"Missing something it needs: ‹name›"**
  — action: install it / turn off.
- Anything else → **"Error in the mod"** — action: *Turn off*, tell the mod's author.
- When several mods patch the failing method: "‹A› or ‹B›" with the transpiler owner(s) first; no single blame.

### Notice
- A small card drawn by Celestine's own OnGUI, menu closed or open: "‹Mod› is causing errors · ‹kind›" with
  **Turn off · Ignore · Don't ask again**. Turn off uses `ModSession.Switch` (live or restart bar, as today).
- Trigger: an attributed error while the mod loads/starts, or one attributed game-version or missing-part error at any
  time (those don't pass, and one inside the game's own setup can leave the game broken), or ≥ N attributed errors
  within a short window during play (builder picks N and the window; start with 10 in 10 s).
- One notice per mod per session; muted mods (persisted list) never get one.

### Mod page and list
- A loaded mod with recorded problems gets the yellow dot (action needed); its page gets a **Problems** section:
  kind, plain words, action buttons, error count, and a **Details** fold (exception text, member, patched method,
  first stack lines). "Don't ask again" is undone here.
- Failed rows (load failures) run their existing error through the same classifier for the plain-words line.

### Crash guard
- Before each mod's load (launch) or live start (switch on, reload), write `celestine/starting.json` with the mod id;
  clear it when the step returns (success or caught failure).
- At launch, if the file exists, the previous run died during that mod: add it to the off list before loading, and
  show a notice "The game closed while ‹Mod› was starting, so it's off now" with **Turn back on** and **Keep off**.

### Files
- `celestine/starting.json` (crash guard), `celestine/diagnosis.json` (muted mod ids). Problems themselves are
  session-only, plus lines in `latest.log`.

### Calls made after the builder check (owner to confirm while reading)
- **Crash guard scope:** load and live start only. A crash during play (mod already running) is the non-goal above.
- **Caught load/start failure:** `starting.json` is cleared, nothing goes in the off list; the Failed row and (rule 1)
  the notice cover it. The guard only acts when the process died.
- **Mod-logger attribution (rule 3):** Celestine's own logger adapters (UMM ModEntry.Logger, MelonLogger instance,
  native ILog) already know the mod id; their error lines report straight to the diagnosis with that id, for all three
  kinds. Unity's log callback stays stack-only.
- **Reload / switch off:** a mod's recorded problems, counts and "notified this session" flag reset when it reloads,
  is switched off, or is switched on again. "Don't ask again" persists (file). "Ignore" means: no more notices for this
  mod until it is reloaded or switched.
- **Several owners of a failing patched method:** one card naming the candidates ("‹A› or ‹B›", transpiler owners
  first), a Turn off button per candidate; Don't ask again mutes every mod on the card. Each candidate's page lists the
  problem.
- **Turn off from the card:** calls `ModSession.Switch` as the switch does, showing the same "Also turns off: …" line;
  a non-live switch uses the existing restart bar.
- **What a "mod" is:** a frame in a mod's own assemblies (any loaded copy). Frames in shared libraries (0Harmony,
  MonoMod, game assemblies, Celestine) blame nobody; an error with only those is unattributed (recorded, no notice).
- **Update link:** `Application.OpenURL` — UMM `HomePage` (its `Repository` is the update-check JSON, not a page); Melon `DownloadLink`; none → the action
  is only Turn off; the advice line already says to update if a newer version exists.

## Constraints

- Mono / net472 profile, IMGUI only; no new dependencies.
- No AGPL or UMM/ML source copied.
- Menu strings in EN, KO, ZH (zh machine-translated, as today).
- Must not throw into Unity's log callback (a throw there recurses).

## Left to the builder

- Exact threshold, window, and per-frame parse budget.
- How to map an assembly to a mod (ModAssemblies' origin paths vs. the session's loaded mods).
- Card position/style within the existing MenuStyles look.
- How the classifier unwraps TargetInvocation/TypeInitialization wrappers.
