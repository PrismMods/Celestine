## ADOFAI backward compatibility on macOS

- [ ] Finish testing **2.9.8 r136**. On 2026-12-15, public build 21638462 on macOS arm64 with local Celestine 1.0.0.0 loaded both mods and displayed the menu. The Steam branch `older-2.9.8` (23805287) remains untested.
- [ ] Refine text alignment and spacing on Unity 2022.3.62f2. The dynamic system font renders English and Korean, but the RainingKeys settings still look uneven.
- [ ] Add a compatibility layer for PrismLib and Facet on ADOFAI v2. Verify both libraries and dependent mods on 2.9.8 r136.
- [ ] Start with a clean mod set. Check Steam launch, reaching level select, Ctrl+F10, playing a level, quitting, and relaunching. Then test UMM and MelonLoader mods separately.
- [ ] Verify returning to the current Steam build and check save backups. A successful download or signature repair alone does not establish loader compatibility.
- [x] Smoke-test **1.16.0 r88** on macOS arm64 (Unity 2021.2.15f1). Steam launch, Korean menu, clean relaunch, UMM update callback and native sample patch passed on 2026-12-15.
- [ ] Test older real mods and gameplay on 1.16.0. RainingKeys 0.5.1 fails to read its Unity 2022 asset bundle. Verify offline relaunch and Intel separately.
- [ ] Investigate 2.0.0 r89 and earlier Unity versions separately. Keep macOS 1.16.0 and 2.9.8 experimental.
