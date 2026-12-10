# Phase 0 spike findings (host part, 2026-12-10)

Work dir: `/private/tmp/claude-501/s/424671882697/scratchpad/spike` (called `spike/` below). `<game>` = `~/Library/Application Support/Steam/steamapps/common/A Dance of Fire and Ice`, which was only read. Nothing was launched or written there. Raw outputs are in `spike/logs/`.

## MonoMod build

**Stock HarmonyX 2.10.2 + MonoMod.RuntimeDetour 22.7.31.1 does not detour on arm64 Mono.**
- Runtime: host `mono` 6.14.1, `/opt/homebrew/Cellar/mono/6.14.1/bin/mono-sgen`, a thin arm64 binary.
- `Harmony.Patch` throws (log: `spike/logs/step2-nuget-arm64.txt`):
  ```
  HarmonyLib.HarmonyException: IL Compile Error (unknown location) ---> System.NullReferenceException: Object reference not set to an instance of an object
    at MonoMod.RuntimeDetour.DetourHelper.GetIdentifiable (System.Reflection.MethodBase method) [0x00005]
    at MonoMod.RuntimeDetour.ILHook..ctor (...)
    at HarmonyLib.Public.Patching.ManagedMethodPatcher.DetourTo (System.Reflection.MethodBase replacement) [0x0000f]
    at HarmonyLib.PatchFunctions.UpdateWrapper (...)
  ```
- Root cause: the first call to `DetourHelper.Runtime` throws. After that it stays null, which gives the NRE above. Log: `spike/logs/step2-probe-arm64.txt`.
  ```
  PlatformHelper.Current=Bits64, MacOS, ARM
  System.Exception: mprotect returned EACCES
    at MonoMod.RuntimeDetour.Platforms.DetourNativeMonoPosixPlatform.SetMemPerms (...) [0x00043]
    at MonoMod.RuntimeDetour.Platforms.DetourNativeMonoPosixPlatform.MakeWritable (...)
    at MonoMod.RuntimeDetour.DetourHelper.MakeWritable (...)
    at MonoMod.RuntimeDetour.Platforms.DetourRuntimeILPlatform._HookSelftest (...) [0x00035]
    at MonoMod.RuntimeDetour.Platforms.DetourRuntimeILPlatform..ctor () [0x0004a]
    at MonoMod.RuntimeDetour.Platforms.DetourRuntimeMonoPlatform..ctor ()
    at MonoMod.RuntimeDetour.DetourHelper.get_Runtime () [0x00044]
  ```
  `DetourHelper.Native` = `DetourNativeMonoPosixPlatform`.
- The same failure happens with a copy of mono-sgen ad-hoc re-signed with hardened runtime and the **game's exact entitlements**: allow-unsigned-executable-memory, disable-executable-page-protection, allow-dyld-environment-variables and disable-library-validation. Logs: `spike/monoent/`, `spike/logs/step2-*-gameentitlements.txt`.
- **The game's ML-fork copies are the same build.** A variant that references `<game>/MelonLoader/net472/{0Harmony,MonoMod.RuntimeDetour,MonoMod.Utils,Mono.Cecil}.dll` in place (`spike/TestsML/`) fails identically; the module MVIDs in the trace are the same. Log: `spike/logs/step2-ml-arm64.txt`.
- **SHA-256 (Step 3).** NuGet copies are the `lib/net45` (HarmonyX) and `lib/net452` (MonoMod) builds that `dotnet build` copied for net472.

  | File | NuGet | `<game>/MelonLoader/net472` | Match |
  |---|---|---|---|
  | MonoMod.RuntimeDetour.dll | bd7230c2f2b084ab26a3ec5501023020bc17f47eeb6cfaddd1e34fadb656eefb | bd7230c2f2b084ab26a3ec5501023020bc17f47eeb6cfaddd1e34fadb656eefb | yes |
  | MonoMod.Utils.dll | 814a6311e9831ee87e93e0fd34451f274cb1d8103629b6b517fc861374f9ec3f | 814a6311e9831ee87e93e0fd34451f274cb1d8103629b6b517fc861374f9ec3f | yes |
  | 0Harmony.dll | 9846eb9edf64a5e2473342c75b8c5ab37293fb4c27418bc7a5b9a156aa0d7214 | 9846eb9edf64a5e2473342c75b8c5ab37293fb4c27418bc7a5b9a156aa0d7214 | yes |
  | Mono.Cecil.dll (extra) | f66f9786… (0.11.4) | c41bdb9f… (0.11.6) | no |

  All three pairs match, so the `monodis --typedef` diff was skipped. The ML fork adds no ARM types to MonoMod.
- **Where the ML fork's arm64 support actually lives:**
  - Code: `MelonLoader.dll` (`<game>/MelonLoader/net472`, built from `obj/arm64/Release/net472`), type `MelonLoader.Fixes.MonoMod.MacOSArm64NativeDetourPlatform`. `MelonLoader.Core` installs it before it creates its first Harmony instance: `DetourHelper.Native = new MacOSArm64NativeDetourPlatform(new DetourNativeARMPlatform())`.
  - What it does: it wraps stock `DetourNativeARMPlatform`. `MakeWritable` is skipped, and `Apply` and `Copy` write through a P/Invoke, `MLMacOSJitCopy`, from `MelonLoader.Bootstrap.dylib` (export `_MLMacOSJitCopy`), plus `sys_icache_invalidate`.
  - The bootstrap imports `pthread_jit_write_protect_np`, `mprotect` and `mach_vm_region_recurse`.
  - Licence: MelonLoader ships `MelonLoader/Documentation/LICENSE.md`, which is Apache 2.0. The fork's own licence was not checked.
- **A small reusable arm64 backend works on host.** About 40 lines of C#, in `spike/Tests/Arm64Backend.cs` and the same class in `spike/Spike/Hooks.cs`, plus about 10 lines of C in `spike/native/spikejit.c`.
  - How it works: it uses the same shape as ML's wrapper. Stock `DetourNativeARMPlatform` builds the jump into a temporary buffer. A native helper then flips the thread to JIT-write mode (`pthread_jit_write_protect_np(0)`), runs `memcpy`, flips back, and calls `sys_icache_invalidate`. `MakeWritable` and `MakeExecutable` do nothing.
  - Result: with stock NuGet HarmonyX 2.10.2 and MonoMod 22.7.31.1, the postfix makes the method return 2, and after `UnpatchSelf()` it returns 1 again. Command: `SPIKE_BACKEND=1 mono -O=-aot Tests.exe` prints `Test Count: 2, Passed: 2`. Log: `spike/logs/step2-nuget-arm64-spikebackend-noaot.txt`.
  - Host caveat: without `-O=-aot`, the NUnit run segfaults in the helper. HarmonyX's `StackTraceFixes.Install` detours an AOT-compiled method in Homebrew's `mscorlib.dll.dylib`, which is r-x and not MAP_JIT (`prot=5`). Log: `spike/logs/step2-nuget-arm64-spikebackend.txt`.
  - The game has no `*.dll.dylib` AOT images. Its Mono (`Contents/Frameworks/libmonobdwgc-2.0.dylib`, x86_64+arm64) imports `pthread_jit_write_protect_np`, `mprotect`, `mmap` and `sys_icache_invalidate`, so its JIT code should be MAP_JIT. This is unverified until the in-game run.
- **x86_64:** no x86_64 Mono exists on this Mac. `/usr/local/bin/mono` is absent, there is no `/usr/local/Cellar`, no `Mono.framework`, and the Homebrew mono is arm64-only. Rosetta is installed, but the x64 detour path was not run on host.

## Startup hook

**Pending the in-game run.** Only hook (a) was built; hook (b), the Cecil pre-patch, was skipped. The kit is `spike/game-kit/` and its source is `spike/Spike/`.

What `Spike.dll` (`Doorstop.Entrypoint.Start()`) does:
1. It writes timestamped lines, with thread id, to `<game>/spike/Logs/spike.log` and creates the directory if needed.
   - The game root comes from `DOORSTOP_PROCESS_PATH`, then the process path (the part before `.app/Contents/MacOS/`), then the parent of Spike.dll's directory.
   - It logs the `DOORSTOP_*`, `DYLD_INSERT_LIBRARIES` and `ARCHPREFERENCE` environment variables, plus the process architecture, CLR version, corlib path and process start time.
2. It registers `AppDomain.AssemblyResolve`, which loads files by simple name from the spike directory. This matters because nothing binding-redirects 0Harmony's `Mono.Cecil 0.10.4.0` reference to the shipped 0.11.4. Host test runs got that redirect from `Tests.exe.config`, which the game does not have.
3. Detour backend:
   - It probes stock `DetourHelper.Runtime` first and logs the outcome.
   - On arm64, if the probe fails, it resets `DetourHelper._RuntimeInit`, installs the wrapper and probes again.
   - The wrapper loads `spike/libspikejit.dylib` (ad-hoc, linker-signed, x86_64+arm64) with `dlopen` and an absolute path.
   - Before each write it checks the region's protection with `mach_vm_region`. It writes MAP_JIT (rwx) regions through the helper and plain RW memory directly. Anything else throws and is logged, rather than crashing.
   - If a `spike/skip-stock` file exists, the stock probe is skipped. This covers the case where the stock probe crashes the game.
4. Hook (a): on `AppDomain.AssemblyLoad` of `Assembly-CSharp`, or at once if it is already loaded, it applies HarmonyX postfixes to:
   - `scrController.Awake`, the target. `monodis` shows `.method private hidebysig instance default void Awake ()` on `scrController : MonsterLove.StateMachine.StateBehaviour`.
   - `scnSplash.Start`, an extra early marker. scnSplash has no Awake; it has `private void Start()`.
5. Each postfix logs `... hit` once. It then logs `Application.version`, `Application.unityVersion`, `SceneManager.GetActiveScene().name` and `Time.realtimeSinceStartup`. Every exception is caught and logged, and `Start` never throws.

Host rehearsal (`spike/Harness`, with a fake `Assembly-CSharp` in `spike/FakeACS` and a fake root in `spike/hostrun/`; log: `spike/logs/host-spike-final.log`):
- stock fails with `mprotect returned EACCES`;
- the wrapper comes up (`Runtime=DetourRuntimeMonoPlatform Native=Doorstop.Arm64JitPlatform`);
- `hook: patched scrController.Awake` and `hook: patched scnSplash.Start` are logged from inside the AssemblyLoad handler;
- `postfix scrController.Awake hit` is logged once for two calls.

Unity APIs could not be exercised on host: UnityEngine.CoreModule is missing there, and the failure was caught and logged.

## Target framework

- Host: a `netstandard2.1` library (`spike/Lib`, which references `netstandard 2.1.0.0`) loads and runs on Mono 6.14.1 from a net472 exe (`Test Count: 1, Passed: 1`).
- The game ships `Contents/Resources/Data/Managed/netstandard.dll` 2.1.0.0 and `mscorlib.dll` 4.0.0.0.
- `Spike.dll` is netstandard2.1 and references 0Harmony 2.10.2.0, MonoMod.RuntimeDetour 22.7.31.1 (net45/net452 builds) and UnityEngine.CoreModule (compiled against the game's copy, which is not shipped).
- **In-game: pending.** The first `spike.log` line, `Start`, proves that netstandard2.1 loads under the game's Mono.

## Doorstop macOS

- **Asset:** `doorstop_macos_release_4.6.0.zip` from release v4.6.0 (published 2026-10-19T12:40:30Z).
  - Size: 42515 bytes.
  - SHA-256: `8282e8ec37abc81bbf736d12c315fdb78b0418654fb57be9e40858649953ccb7`. This equals the digest the GitHub API gives for the asset.
  - Saved at `spike/dl/doorstop/` and unpacked to `spike/dl/doorstop/unpacked/`. Nothing in it was executed.
- **Contents:**
  - `LICENSE`
  - `universal/run.sh`, sha256 `991dfa76…`
  - `universal/.doorstop_version` (`4.6.0`)
  - `universal/libdoorstop.dylib`: 120368 bytes, x86_64+arm64+arm64e, ad-hoc linker-signed, sha256 `68a53bf977712692aed66f4acddfd8b722b9fa404624309c74e97c928009b758`
- **The dylib's environment variables:** `DOORSTOP_ENABLED`, `DOORSTOP_TARGET_ASSEMBLY`, `DOORSTOP_BOOT_CONFIG_OVERRIDE`, `DOORSTOP_IGNORE_DISABLED_ENV`, `DOORSTOP_MONO_DLL_SEARCH_PATH_OVERRIDE`, `DOORSTOP_MONO_DEBUG_ENABLED`, `DOORSTOP_MONO_DEBUG_ADDRESS`, `DOORSTOP_MONO_DEBUG_SUSPEND`, `DOORSTOP_CLR_RUNTIME_CORECLR_PATH` and `DOORSTOP_CLR_CORLIB_DIR`, all exported by run.sh. It also reads or sets `DOORSTOP_DISABLE`, `DOORSTOP_INITIALIZED`, `DOORSTOP_INVOKE_DLL_PATH`, `DOORSTOP_MANAGED_FOLDER_DIR`, `DOORSTOP_PROCESS_PATH`, `DOORSTOP_DLL_SEARCH_DIRS`, `DOORSTOP_MONO_LIB_PATH` and `DOORSTOP_REDIRECT_OUTPUT_LOG`. The entry point string is `Doorstop.Entrypoint:Start`.
- **run.sh variables:**
  - `executable_name=""`: `$1` (Steam's `%command%`, the .app) overrides it.
  - `archpreference="arm64,x86_64"`, `enabled="1"`, `target_assembly="Doorstop.dll"`, `boot_config_override=`, `ignore_disable_switch="0"`, `dll_search_path_override=""`, `debug_enable="0"`, `debug_address="127.0.0.1:10000"`, `debug_suspend="0"`, `coreclr_path=""`, `corlib_dir=""`.
  - Command-line overrides exist (`--doorstop-target-assembly` and others).
- **How the target is set:** `target_assembly` goes through `abs_path`, which resolves a relative path against **the run script's own directory**, not the game root. So the kit's run.sh uses `target_assembly="Spike.dll"`, which becomes `<game>/spike/Spike.dll`. Writing `spike/Spike.dll` would resolve to `<game>/spike/spike/Spike.dll`.
- **Launch mechanics:**
  - On Darwin, run.sh always ends with `exec arch -e DYLD_LIBRARY_PATH=<script dir>/:… -e DYLD_INSERT_LIBRARIES=libdoorstop.dylib[:$STEAM_DYLD_INSERT_LIBRARIES] <app>/Contents/MacOS/<CFBundleExecutable>`, with `ARCHPREFERENCE=$archpreference` exported.
  - Because of that, **wrapping run.sh in `arch -x86_64` does not change the game's architecture.** Checked: under an outer `arch -x86_64`, `ARCHPREFERENCE=arm64,x86_64 arch -e … /bin/sh -c "uname -m"` prints `arm64`. The kit's dry run also started the fake game as arm64.
  - `ARCHPREFERENCE` cannot come from the launch option, because run.sh overwrites it. The x86_64 path is a copy of the script, `run_x64.sh`, with `archpreference="x86_64"`.
- **Kit edits to run.sh** (marked `# spike:`):
  1. `target_assembly="Spike.dll"`.
  2. A relative `$1` is resolved against `$PWD`. Stock run.sh would resolve it against the script's directory, which is wrong when the script is in a subdirectory.
  3. `DYLD_INSERT_LIBRARIES` gets the absolute `<script dir>/libdoorstop.dylib` instead of a bare leaf name. The game root already has a different `libdoorstop.dylib`, so the bare name could pick the wrong file. That one is x86_64+arm64, sha256 `cb4aaa97bd9a08178ac2d165b33284b744d18498d5dec5a07fc2b6f6d87d80b9`, and the kit does not touch it.
- **Dry run:** the kit scripts ran against a fake universal app with a self-built dummy `libdoorstop.dylib` (`spike/dryrun/`). They resolve both an absolute and a relative `%command%` and keep `STEAM_DYLD_INSERT_LIBRARIES` after Doorstop. They set `DOORSTOP_TARGET_ASSEMBLY=<root>/spike/Spike.dll`, run.sh starts the game as arm64, and run_x64.sh starts it as x86_64.
- **Game binary:**
  - `ADanceOfFireAndIce.app/Contents/MacOS/ADanceOfFireAndIce` is universal (x86_64, arm64).
  - Signature: hardened runtime (`flags=0x10000(runtime)`), TeamIdentifier not set, signed Nov 17, 2026.
  - Entitlements: allow-dyld-environment-variables, allow-unsigned-executable-memory, disable-executable-page-protection, disable-library-validation, device.camera, network.client.

## Baseline startup

- Sources: `<game>/MelonLoader/Logs/` holds 2 logs. `Latest.log` is byte-identical to `26-12-10_19-4-11.log`.
- **Only 1 launch has the current mod set, so there is no median.** Comparable launches: 1, and at least 3 are needed.
- **Line choice:** no ML line marks the main menu. Offsets are from the first log line (`[..] ------------------------------`).
  - Stable line: `[UMMBridge] Mods Dir button added to UMM window` (printed once UMM's UI exists).
  - ML core's last own startup line: `Support Module Loaded`.
  - Last line before idle: the last line before `Preferences Saved!`, which is printed at quit.

| Log | Mod set | Support Module Loaded | Mods Dir button added | Last startup line |
|---|---|---|---|---|
| 26-12-10_19-3-29.log | ML 0.7.3, UMMBridge 1.2.1-fork.1, UserLibs 0Harmony/UnityModManager/dnlib (same hashes); **UMM loaded no UMM mods** | 0.480 s | 1.500 s | 2.167 s (`CREPLAY.Creplay` warning) |
| 26-12-10_19-4-11.log | same ML side; UMM loaded QuartzUmm, Sapphire, Topaz, PrismLib, Facet | 0.535 s | 8.156 s | 12.870 s (`Transpiler bridge: wrapped PrismLib.Bootstrap.PrismGate.RedirectMouse (wrapper #5)`) |

- `<game>/UMMMods`, `Mods` and `UserLibs` all have mtime 19:04, so the mods were installed between the two launches.
- Both logs print `Game Arch: x86`, although the ML bootstrap is arm64-only and `setup_helper.sh` forces `arch -arm64`. That label is ML's own.
- The time from process start to ML's first line is not captured in these logs. The kit logs `processStart`.

## Toolchain

Run from `spike/`. dotnet SDK 11.0.100 and mono 6.14.1 (arm64), both at `/opt/homebrew/bin`.
- `dotnet build Tests/Tests.csproj`
  - Builds `Lib` (netstandard2.1) and `Tests` (net472 exe). Tests uses PackageReferences `Microsoft.NETFramework.ReferenceAssemblies 1.0.3` (`PrivateAssets=all`), `NUnitLite 3.14.0`, `HarmonyX 2.10.2` and `MonoMod.RuntimeDetour 22.7.31.1`.
  - Workaround: a plain `ProjectReference` from net472 to netstandard2.1 fails with `error NU1201: Project Lib is not compatible with net472 (.NETFramework,Version=v4.7.2). Project Lib supports: netstandard2.1`.
  - Adding `SetTargetFramework="TargetFramework=netstandard2.1" SkipGetTargetFrameworkProperties="true"` still fails with NU1201. `ReferenceOutputAssembly="false"` plus a HintPath `Reference`, without `SkipGetTargetFrameworkProperties`, fails with `error : Project '../Lib/Lib.csproj' targets 'netstandard2.1'. It cannot be referenced by a project that targets '.NETFramework,Version=v4.7.2'.`
  - What works: `<ProjectReference Include="../Lib/Lib.csproj" ReferenceOutputAssembly="false" SkipGetTargetFrameworkProperties="true" />` plus `<Reference Include="Lib" HintPath="../Lib/bin/Debug/netstandard2.1/Lib.dll" />`. Build order is kept and Lib.dll is copied to bin.
- `mono Tests/bin/Debug/net472/Tests.exe` gives `Test Count: 1, Passed: 1` for the Lib-only test. With the Harmony test it gives `Test Count: 2, Passed: 1, Failed: 1`, the arm64 failure above.
- `SPIKE_BACKEND=1 mono -O=-aot Tests/bin/Debug/net472/Tests.exe --labels=All` gives `Test Count: 2, Passed: 2`.
- `dotnet build TestsML/TestsML.csproj && mono TestsML/bin/Debug/net472/TestsML.exe`: this is the game-DLL variant, using `<Reference><HintPath>$(MLDir)/….dll</HintPath><Private>true</Private></Reference>`.
- `dotnet build Spike/Spike.csproj`
  - Target is netstandard2.1, with HintPath references to the NuGet `lib/net45` and `lib/net452` DLLs and the game's `UnityEngine.CoreModule.dll` (`Private=false`). It builds with 0 warnings.
  - Kit DLLs: Spike, 0Harmony, MonoMod.RuntimeDetour and MonoMod.Utils from `Spike/bin`, plus Mono.Cecil{,.Mdb,.Pdb,.Rocks} 0.11.4 from `Tests/bin`.
- `clang -arch arm64 -arch x86_64 -dynamiclib -O2 -install_name @rpath/libspikejit.dylib -o native/libspikejit.dylib native/spikejit.c`
- Host rehearsal: `DOORSTOP_PROCESS_PATH=… DOORSTOP_INVOKE_DLL_PATH=… mono -O=-aot Harness/bin/Debug/net472/Harness.exe <root>/spike/Spike.dll hostrun/Assembly-CSharp.dll`
- `csc` (mono's) built `logs/probe.exe`.
- Note: the `Mono.Cecil` 0.10.4 to 0.11.4 binding redirect is generated in `Tests.exe.config` (`AutoGenerateBindingRedirects`).

## Open

- **Startup hook:**
  - Does Doorstop 4.6.0 call `Spike.dll` under the game's Mono on arm64 and on x86_64 (run_x64.sh)? The `Start` line answers this.
  - Does the `AssemblyLoad(Assembly-CSharp)` postfix on `scrController.Awake` fire at the main menu?
  - Is `Application.version` safe to call from that postfix?
- **arm64 detours in-game:**
  - Does stock MonoMod fail in the game as it does on host (`mprotect returned EACCES`), even with the game's entitlements? Could it crash instead? If so, use `skip-stock`.
  - Does the spike wrapper detour there? The region `prot=0x707` lines show whether JIT code is MAP_JIT.
- **x86_64 in-game:** does stock MonoMod work (the expected result), and are the timings comparable?
- **Decision for the builder or owner:** a reusable arm64 backend does exist, and it is small: about 40 lines of C# and about 10 lines of C, the same design as the ML fork's Apache-2.0 `MacOSArm64NativeDetourPlatform` + `MLMacOSJitCopy`. Two choices are open:
  - Ship it as our own code, or port ML's with attribution.
  - Handle non-MAP_JIT targets. ML's bootstrap imports `mprotect` and `mach_vm_region_recurse`, which suggests it does.
- **Baseline:** 2 more launches with the current mod set are needed for a median, or a decision to accept the single 12.87 s or 8.16 s figure. Main-menu timing needs a line that both setups print; the kit's `postfix scrController.Awake` line plus `processStart` can serve as that for the new loader.
- **Launch option:** Steam's current ADOFAI launch option (from `localconfig.vdf`) is `"<game>/setup_helper.sh" %command%`, not `melonloader-launch.sh`. HOW-TO restores setup_helper.sh.
- Doorstop 4.6.0's libdoorstop.dylib exports `_doorstop_jit_memcpy` (nm -gU). Celestine can P/Invoke it for the arm64 MAP_JIT write instead of shipping its own native helper (libspikejit.dylib); check this in the in-game run or Task 7. (controller, 2026-12-10)

## In-game result (controller, 2026-12-10, owner's Apple Silicon Mac; full log: spike-ingame.log in this workspace)
- **arm64 native:** Doorstop 4.6.0 started Spike.dll (arch=Arm64). Stock MonoMod failed exactly as on host (`mprotect returned EACCES`); the arm64 wrapper (Native=Doorstop.Arm64JitPlatform) patched fine. Hook (a) worked: `AssemblyLoad Assembly-CSharp` → patched `scrController.Awake` and `scnSplash.Start` → both postfixes hit. Unity APIs are safe inside the `scnSplash.Start` postfix (`Application.version=3.4.0`, `unityVersion=6000.3.25f1`, scene names). Process start → `scrController.Awake` in scnLevelSelect: 10.46 s, no mods.
- **x64 (Rosetta, run_x64.sh):** stock MonoMod works (Native=DetourNativeMonoPosixPlatform), same hooks hit. Process start → level select: 17.8 s.
- **Startup hook decision:** (a). Mods load from the first `scnSplash.Start` postfix (earliest point where Unity APIs work); (b) not needed.
- **Target framework:** netstandard2.1 Spike.dll loaded and ran in game.
- **Baseline:** ML+UMMBridge has no process-start→level-select marker. Compare in Task 8 with the same marker (Celestine logs processStart and scrController.Awake) against ML's first-log→last-startup-line 12.87 s as a rough reference; owner launches for a proper median stay open.
- **Steam:** launch option was switched in localconfig.vdf with Steam closed and restored to setup_helper.sh afterwards; spike/ and the config backup were deleted.
