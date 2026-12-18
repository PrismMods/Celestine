# Mod pages in the Celestine menu — design

Status: draft for the owner's approval, 2026-12-11.

## Why
UMM and ML mods draw their own settings with IMGUI. They now get a dark skin (commit 5ff8af4), but they still read as foreign:
- tiny arrows (JipperResourcePack (JRP) gives its arrows its own style, which skips the skin);
- long nested checklists in one scroll;
- each mod's own colour editor.

The owner wants these pages to look and read like the rest of Celestine and Celestine Client.

## Goals
1. **The mod list loses its on/off dots.** The status text ("Loaded", "Off", "Failed", "Unsupported") already says it (owner). A mod's on/off switch moves to its page header, beside its name.
2. **Every control a mod draws is restyled** while its page draws, including controls the mod gave its own style (approach B, owner).
3. **Pages and a path bar** (owner):
   - The mod's page (the root) shows only its top-level items.
   - Each top-level section opens on its own page.
   - A path bar ("JipperResourcePack › BPM") replaces the page title. Each segment is clickable.
   - Deeper levels stay inline on their page, as chevron rows.
4. **What counts as a top-level section:**
   - an arrow foldout (a Toggle whose text is `▶`, `◢`, `▼`, `►`, `▸` or `▾`);
   - or a top-level toggle with indented content drawn under it. This is AdofaiTweaks' (AT) tweaks: a tweak gets a page while it is on, and its row is a plain switch while it is off (owner).
5. **Colour settings use Celestine's colour control** (owner): the same one native settings use (R, G, B, A sliders, swatch, hex). It replaces two patterns:
   - a run of rows labelled `R`, `G`, `B` (optionally `A`), each with a slider (JRP's `ColorCache`), optionally next to a `Hex`/`Hex:` text field;
   - a lone hex field (AT's `Hex:`).
6. **Fallback:** a page whose structure can't be read draws as today, restyled. Examples: a mod that lays out by fixed positions (`GUI.*` with its own rects) or draws no indentation.

## Non-goals
- Rebuilding a mod's UI from a model of it, or reading its settings objects: the mod's code still draws and owns every value (approach C was dropped).
- Pages below the top level.
- Changing how or where mods save settings.
- Native Celestine settings (`SettingField`) keep their layout. Only their toggle control changes, so one switch is used everywhere (my call).

## Anti-goals (a failure even if it works)
- A mod control that stops working, changes a value the user didn't change, or saves at a different time.
- Any cost while the menu is closed, or on pages other than the one drawn.
- One mod's page breaking another's.
- A page that shows controls from outside its section.
- Accepted exception (ruling M15): the root page returns "closed" for every top-level arrow, so a mod that saves its expansion state (AT's `IsExpanded`) saves it closed. It is UI state, not a setting. *(implementation note, 2026-12-11)*.

## Approaches considered
- **A, skin only.** Cheap, but controls a mod styles itself stay foreign, and nesting stays one long scroll.
- **B, skin plus recognising controls** (chosen). While a mod's page draws, Celestine intercepts the mod's GUILayout controls, restyles them and adjusts what they show.
- **C, rebuild each page from a recorded model.** Dropped: values and clicks live in the mod's code every frame, so a rebuilt page breaks interaction.

Pages and the path bar (owner) are built on B: Celestine decides which of the mod's controls are visible; the mod keeps drawing them.

## How it works
### Hooks
Harmony prefixes/postfixes go on the IMGUI entry points mods use:
- `GUILayout.Toggle`, `Button`, `Label`, `TextField`, `HorizontalSlider` (and their overloads' common inner methods);
- `GUILayout.Space`, `BeginHorizontal`/`BeginVertical`.

They are installed the first time a mod page draws, and do nothing unless a "drawing mod page" flag is set. Celestine sets the flag only around `row.DrawCustom()`.

### A record of the page
- Each drawn control is recorded in order: kind, text, value, style, indentation (its rect's x from `GUILayoutUtility.GetLastRect`, relative to the page) and its group nesting.
- IMGUI runs a Layout pass and then the event pass, and both must lay out the same controls. So decisions use the record from the previous complete frame, never the frame being drawn.
- The record is rebuilt every frame the page is visible, so a section that appears when the user turns on a tweak shows up a frame later.
- **Indentation without rects** *(my call)*: hidden controls have no rect, and a closed section's children are never drawn. So structure comes from what is always recorded:
  - each control's group nesting depth;
  - the sum of `GUILayout.Space` calls before it in its horizontal group.

  Rect x is used only as a tiebreak when it's known.
- **On a page change**, Celestine draws the mod once with nothing hidden but inside a zero-height clipped group: invisible and not clickable. That records the newly opened section, and the page shows from the next frame, about 16 ms later *(my call)*.
  - Built differently *(implementation note, 2026-12-11)*: the probe frame draws the opened section's arrow open and hides every control (each returns its incoming value), not a zero-height clipped group. Hidden controls take no space and draw nothing, so the page is blank for that one frame.

### Structure from the record (pure code, unit-tested)
- **Top level** = the smallest indentation among controls that aren't inside a section.
- **A section starts** at a top-level arrow toggle, or at a top-level toggle followed by more-indented controls.
- **A section ends** at the next control at top-level indentation.
- **Section identity** *(my call)*: its position among the top-level sections plus its header text. The saved path matches both; if either changed (the language changed, a tweak turned off), the page falls back to the root.
- **Fallback threshold** *(my call)*: the whole page falls back, never part of it. It does so when:
  - no section and no header row is found (no arrow and no top-level toggle with indented content). *(Implementation note, 2026-12-11: a page with header rows but no sections, e.g. AdofaiTweaks with every tweak off, is a root of plain rows, not a fallback.)*
  - or the mod drew anything with fixed-rect `GUI.*` calls during the page. The hooks also see `GUI.Toggle`/`Button`/`Label`/`TextField`/`Slider`, only to detect this.
- **Header text** is the text of the toggle or label in the same horizontal group as the arrow. JRP draws `[▶][☐ BPM]`; AT draws `[☐][Disable Effects][- description]`.
  - An empty-text arrow counts only before a toggle title (AT, JRP's 판정 타이밍 범위). `[☐][Label]` is the mod's own checkbox and is drawn as the mod draws it. Only glyph arrows (`▶`, `◢`…) are forced open or closed; an empty one is hidden and keeps its state *(implementation note, 2026-12-11)*.
- **Colour runs:** consecutive groups whose first label is `R`, `G`, `B` (and `A`), each holding one slider, with an optional `Hex`/`Hex:` field just before or after. Slider range 0–1 or 0–255.
- **Lone hex field:** a text field whose label is `Hex`/`Hex:` or whose value matches `#?[0-9A-Fa-f]{6}([0-9A-Fa-f]{2})?`, with no R/G/B run beside it.
  - Built narrower *(implementation note, 2026-12-11)*: a lone hex field needs both a label ending in `Hex` and a value matching the pattern.

### What each page shows
**Root page:**
- Every top-level arrow returns "closed" to the mod, so the mod doesn't draw the section's children.
- Where a section's children are drawn anyway (an AT tweak that is on), they are hidden: they take no space and draw nothing, and their controls return their incoming value unchanged.
- Each section becomes one row: switch (if the header had a checkbox), title, then the header's other controls as the mod drew them (restyled), then `›`. Examples of those controls: JRP's colour-group `Reset` button, its current-font label.
- Clicking the row's empty area opens the section's page. Clicking a control works the control.
- AT's grey description text after a tweak's name is dropped from the row.
  - Also on the section page's header row *(implementation note, 2026-12-11)*.
- Header controls are never hidden, so no mod feature becomes unreachable *(my call)*.
  - Exception (ruling M16) *(implementation note, 2026-12-11)*: a header's title is hidden and redrawn by Celestine as a label. When the title is a mod Button, that happens only on root rows, whose click opens the page. On rows that open no page (a section page's header, a chevron row), the mod's Button stays its own control, so its action still works.

**Section page:**
- That section's arrow returns "open". Every control outside the section is hidden as above.
- The section's header (its switch and other header controls, without the arrow) is drawn as the page's first row, under the path bar *(my call)*.
- Inside the section, deeper arrows are drawn as chevron rows.

**Hiding** is the main technical risk.
- The idea: a hidden control's rect request returns a zero-size rect, its draw is skipped, and it returns its incoming value.
- Skipping a control also skips its `GetControlID`, which can shift keyboard focus and control ids. The spike checks that a focused text field on a page keeps focus while things around it hide.
- The implementation plan starts with a throwaway in-game spike on JRP and AT to prove it, before the rest is built.
- **If the spike fails** *(my call)*: try the second route once — draw the hidden spans inside zero-height clipped groups, so they still run but take no space and can't be seen or clicked. If that also fails, stop and bring it back to the owner. Approach A plus the switch and list changes would still ship, but pages, hidden children and colour runs would not.

**Colour runs:**
- On the run's first slider, Celestine draws its colour control.
- Each slider in the run is hidden and returns the channel value from Celestine's control (scaled to the slider's range).
- The hex field returns the matching hex text (keeping the mod's `#` habit and case).
- The mod sees ordinary user input through its own calls, so its change callbacks and saving run as before.
- The mod's own Reset button stays.
- **Exact write-back rule** *(my call)*, so no value changes that the user didn't change:
  - a channel's slider returns a new value only in the frame the user changed that channel in Celestine's control; otherwise it returns its incoming value;
  - the mod's per-channel number boxes (JRP draws one per slider) are hidden and return their incoming text;
  - the mod's hex field returns new text only when the user typed in Celestine's hex field, never as a result of a slider change. So a slider drag never makes the mod re-parse hex and round the other channels.
- **Celestine's colour control** is pulled out of `DrawField` into a reusable widget *(my call)*. It gets:
  - an editable hex field (native fields get it too);
  - an RGB-only mode for 6-digit hex and for runs without `A`.

### The look (matches Celestine Client and the rest of the menu)
- **Switch:** a small pill track with a round knob; accent fill when on, line colour when off. It replaces checkboxes and the dot `FieldDot` in native fields *(my call)*.
- **Section row:** the full-width row style the mod list uses (Panel fill, hairline). Title in the Name style, `›` in Dim, the whole row hover-highlighted.
- **Chevron rows** for deeper arrows: `▸`/`▾` in Dim before the title, the row clickable.
- **Path bar:** segments in the PaneTitle size. Earlier segments are Dim and clickable, the last is Text. Separated by ` › `.
- **Pane header:** path bar, version, then on the right the mod's switch and its status text.
- **Indentation** inside a page is kept but snapped to one step (Px(16)) per level, so nesting reads evenly.
  - Not built (ruling M9) *(implementation note, 2026-12-11)*: the Space hooks can only hide a Space, not resize it, so indents stay as the mod draws them. To build it, add a Space Override in PageHooks.

### State
- A mod switched off in the page header shows its page as today: `DrawDetails` still draws a disabled mod's section.
- Native `SettingField`s stay on the root page, above the mod's own section. Melon preference fields (phase 3) are not paged.
- The open path is kept per mod for the game session *(my call)*.
- If the section it names disappears (the tweak was turned off), the page falls back to the root.

## Testing
- **Fixtures come from real draws** *(my call)*: the spike run also adds a debug switch that writes a page's record to the log. The fixtures are JRP's, AT's and JALib's real sequences, captured in that run (owner approval for the run), not hand-written from this document.
- **Unit tests** (pure, like `MenuModel`). They feed recorded sequences shaped like:
  - JRP's top level (size slider, font row, arrow sections with checkbox headers, credits button);
  - AT's tweak list (tweaks on and off, with indented settings);
  - a JRP colour run with Hex;
  - AT's lone `Hex:`;
  - a fixed-position page that falls back.
- **They check:**
  - sections and their titles;
  - section ends;
  - colour runs and channel scaling;
  - fallback;
  - the path falling back when its section goes away.
- **Hook tests** (on Mono, without the game): with the flag off, the hooks change nothing; with it set, a hidden control returns its incoming value.
- **In-game** (owner approval per run): JRP, AT, JALib.
  - Open each section page and change a setting; check it saves the same as before (settings file diff).
  - Change a colour through Celestine's control.
  - Root page: confirm no section content leaks in.

## Left to the builder
- Exactly which IMGUI methods to hook (find the inner methods the GUILayout overloads share in the game's `UnityEngine.IMGUIModule`).
- The exact pixel values, within the existing `MenuStyles` scale.
- How group nesting is tracked in the record.
- Where it lives. Suggested: `Menu/ModPage.cs` for the hooks and page state, `Menu/PageStructure.cs` for the pure structure code, with the `MenuBehaviour` changes limited to the pane header, the list row and the call around `DrawCustom`.

## Relation to phase 3
This work touches only `Menu/`. Phase 3 tasks 6 and 8 also edit `MenuBehaviour.cs` (Melon preference fields, the Reload button), so their changes and this work's go in one at a time, never at once.
