# Third-party notices

Celestine's pack (`pack.sh`) ships the files below. Celestine's own code is `Celestine.Core.dll`, `UnityModManager.dll`,
`libcelestine_jit.dylib` and `libcelestine_screen.dylib`; everything else, and the parts of those four noted under Components, comes from the projects
listed here. Full licence texts follow the list.

## What each shipped file contains

| File | Components |
|---|---|
| `celestine/legacy/netstandard.dll` (macOS) | Mono class library facade, see `legacy/Mono-LICENSE` |
| `celestine/legacy/Newtonsoft.Json.dll` (macOS) | Json.NET 13.0.3, see `legacy/Newtonsoft-LICENSE.md` |
| `celestine/Celestine.Core.dll` | Celestine; code ported from UMMBridge; approach from MelonLoader (no code copied) |
| `celestine/UnityModManager.dll` | Celestine (a reimplementation of UnityModManager's public surface; no UMM code) |
| `celestine/libcelestine_screen.dylib` (macOS) | Celestine |
| `celestine/libcelestine_jit.dylib` (macOS) | Celestine; approach from MelonLoader (no code copied) |
| `celestine/0HarmonyX.dll` | HarmonyX 2.10.2, modified (see Components), with JetBrains.Annotations attribute definitions |
| `celestine/MonoMod.RuntimeDetour.dll`, `celestine/MonoMod.Utils.dll` | MonoMod 22.7.31.1 |
| `celestine/Mono.Cecil.dll`, `.Mdb.dll`, `.Pdb.dll`, `.Rocks.dll` | Mono.Cecil 0.11.4; `Mono.Cecil.Mdb.dll` includes Mono's `Mono.CompilerServices.SymbolWriter`; `Mono.Cecil.Pdb.dll` includes `Microsoft.Cci.Pdb` (MS-PL) |
| `celestine/0Harmony.dll` | Harmony 2.3.6, modified (see Components), with what its release merges in (assembly versions as recorded in the binary): MonoMod.Core 1.2.3.0, MonoMod.Utils 25.0.8.0 (with MonoMod.Cil and MonoMod.ModInterop), MonoMod.Backports 1.1.2.0 (backports of .NET runtime code: `System.Memory`, `System.Buffers`, `System.ValueTuple`, `System.HashCode` and others), MonoMod.ILHelpers 1.1.0.0, MonoMod.Logs (version not recorded), MonoMod.Iced 1.21.0.0 (Iced), Mono.Cecil 0.11.5.0 with Mdb (`Mono.CompilerServices.SymbolWriter`), Pdb (`Microsoft.Cci.Pdb`, MS-PL) and Rocks |
| `celestine/dnlib.dll` | dnlib 3.1.0, unmodified |
| `celestine/THIRD_PARTY_NOTICES.md` | this file |
| `celestine/DOORSTOP-LICENSE` | Unity Doorstop's licence (LGPL-2.1) |
| `celestine/Fonts/SUIT-Regular.ttf`, `SUIT-Bold.ttf` | SUIT 2.0.5, unmodified (the menu font) |
| `celestine/Fonts/SUIT-LICENSE` | SUIT's licence (SIL OFL 1.1) |
| `libdoorstop.dylib` (macOS) | Unity Doorstop 4.6.0, modified (faster start) |
| `libdoorstop.so` (Linux), `winhttp.dll` (Windows) | Unity Doorstop 4.6.0, unmodified |
| `run.sh` (macOS, Linux) | Unity Doorstop 4.6.0's `run.sh`, modified |
| `doorstop_config.ini` (Windows) | Celestine's Doorstop configuration |

## Components

- **HarmonyX** 2.10.2, MIT, Copyright (c) 2020 BepInEx, https://github.com/BepInEx/HarmonyX: runtime patching. Shipped as `0HarmonyX.dll`, made at build time by `tools/HarmonyUmm` from the NuGet package's `lib/net45/0Harmony.dll`: only the assembly and module name are changed.
- **JetBrains.Annotations** (inside HarmonyX's `0HarmonyX.dll`: `UsedImplicitlyAttribute`, `MeansImplicitUseAttribute` and their flag enums), MIT, JetBrains, https://github.com/JetBrains/JetBrains.Annotations.
- **MonoMod**, MIT, 0x0ade and contributors, https://github.com/MonoMod/MonoMod: MonoMod.RuntimeDetour and MonoMod.Utils 22.7.31.1 (Copyright 2022 0x0ade) as HarmonyX's detour backend; MonoMod.Core, MonoMod.Utils, MonoMod.Backports, MonoMod.ILHelpers and MonoMod.Logs inside `0Harmony.dll`.
- **.NET runtime libraries** (backported inside MonoMod.Backports), MIT, Copyright (c) .NET Foundation and Contributors, https://github.com/dotnet/runtime.
- **Iced** 1.21.0 (as MonoMod.Iced, inside `0Harmony.dll`), MIT, https://github.com/icedland/iced: x86 instruction decoding for MonoMod.Core.
- **Mono.Cecil** 0.11.4 (shipped) and 0.11.5 (inside `0Harmony.dll`), MIT, Copyright (c) 2008 - 2015 Jb Evain, Copyright (c) 2008 - 2011 Novell, Inc., https://github.com/jbevain/cecil: assembly reading and writing. Includes Mono's `Mono.CompilerServices.SymbolWriter` (Mdb) under the same licence.
- **Microsoft.Cci.Pdb** (inside Mono.Cecil.Pdb: the shipped `Mono.Cecil.Pdb.dll` and the copy inside `0Harmony.dll`), MS-PL, Microsoft Corporation: PDB reading.
- **MelonLoader**, Apache-2.0, https://github.com/LavaGang/MelonLoader: source of the macOS arm64 JIT-write approach (wrap MonoMod's `DetourNativeARMPlatform`, write MAP_JIT code under `pthread_jit_write_protect_np`, then `sys_icache_invalidate`). `Arm64JitPlatform.cs` and `native/celestine_jit.c` reimplement it; no MelonLoader code is copied. Celestine's `MelonLoader.dll` (`src/MelonLoader`) reimplements the part of MelonLoader 0.7.3's public API that ML mods call, with the same namespaces, type and member names and signatures so those mods bind to it, and starts each mod in the order MelonLoader does; the implementations are Celestine's own and no MelonLoader code is copied. The repository, but no package, also holds MelonLoader 0.7.3's net35 `MelonLoader.dll` in `vendor/melonloader`, with its licence: a test mod is compiled against it.
- **Tomlet** (Samboy063.Tomlet) 6.2.0, MIT, Sam Byass, https://github.com/SamboyCoding/Tomlet: reads and writes `UserData/MelonPreferences.cfg` for `MelonLoader.dll`, the TOML library MelonLoader 0.7.3 uses. Loaded only when an ML mod is installed.
- **dnlib** 3.1.0, MIT, Copyright (C) 2012-2018 de4dot@gmail.com, https://github.com/0xd4d/dnlib: the NuGet package's `lib/net35/dnlib.dll`, the same file UnityModManager ships. Celestine doesn't use it; mods that count on UMM having it do (JALib). Loaded only when one asks for it.
- **Unity Doorstop** 4.6.0, LGPL-2.1, NeighTools, https://github.com/NeighTools/UnityDoorstop (source for this release: https://github.com/NeighTools/UnityDoorstop/tree/v4.6.0): injects Celestine into the game. `libdoorstop.dylib` is built from that source with one change, `vendor/doorstop/macos/plthook-slot-names.patch` in Celestine's repository (https://github.com/PrismMods/Celestine), which also gives the build command: the release's own build named every UnityPlayer import by calling `dladdr` on every `__got` slot, about 6 s before the game started; the license text is in `DOORSTOP-LICENSE` next to this file. `run.sh` is that release's `universal/run.sh`, changed for Celestine (bash, Celestine's target assembly, a relative `%command%` resolved against the caller's folder, an absolute `DYLD_INSERT_LIBRARIES` path; marked `celestine:` in the script). The Linux pack ships `x64/libdoorstop.so` from `doorstop_linux_release_4.6.0.zip` (sha256 `63a8a2aeb368c401e10ceb161b1e0a67c6e8307ca06ebee1303a23907b2dd798`) unmodified, with the same `run.sh`; the Windows pack ships that release's `winhttp.dll` unmodified. Both under the same licence.
- **UMMBridge** (fork by the project owner), MIT, Copyright (c) 2026 HitMargin: the Cecil rewrite of mod assemblies, the `Assembly.LoadFrom` interception and the mod-folder assembly resolver in `src/Celestine.Core/Loading/ModAssemblies.cs` are ported from its `AssemblyInterceptor`; the patch routing, registry mirroring, native detour hooks and JALib claims in `src/Celestine.Core/Umm/UmmBridge.cs` from its `Bridge` and `AssemblyInterceptor.ClaimJALibPatchTargets`; and `src/Celestine.Core/Umm/TranspilerBridge.cs` from its `TranspilerBridge`.
- **Harmony** (Lib.Harmony) 2.3.6, MIT, Copyright (c) 2017 Andreas Pardeike, https://github.com/pardeike/Harmony: the Harmony that UnityModManager mods are built against. Shipped modified as `0Harmony.dll`, made at build time by `tools/HarmonyUmm` from the NuGet package's `lib/net48/0Harmony.dll`: strong name removed, and the bodies of `PatchTools.DetourMethod` and `AccessTools.Identifiable`, the starts of `PatchFunctions.UpdateWrapper`, `HarmonySharedState.UpdatePatchInfo` and `Harmony.Patch` changed to call `Celestine.UmmBridge`; the rest is unmodified. That build step is ported from UMMBridge's `AssemblyInterceptor` (above).

- **SUIT** 2.0.5, SIL Open Font License 1.1, SUNN, https://github.com/sun-typeface/SUIT (tag v2.0.5, `fonts/static/ttf`): the menu's font. Shipped unmodified; the licence text is in `Fonts/SUIT-LICENSE`.

## Licence texts

The MIT licence, once per copyright holder:

### Harmony (Lib.Harmony)

```
MIT License

Copyright (c) 2017 Andreas Pardeike

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### HarmonyX

```
MIT License

Copyright (c) 2020 BepInEx

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### MonoMod

```
MIT License

Copyright 2022 0x0ade
Copyright (c) 2015 - 2020 0x0ade

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### .NET runtime libraries (MonoMod.Backports)

```
MIT License

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Iced

```
MIT License

Copyright (C) 2018-present iced project and contributors

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Mono.Cecil

```
MIT License

Copyright (c) 2008 - 2015 Jb Evain
Copyright (c) 2008 - 2011 Novell, Inc.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Tomlet

```
MIT License

Copyright (c) 2021 Sam Byass

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### dnlib

```
Copyright (C) 2012-2018 de4dot@gmail.com

Permission is hereby granted, free of charge, to any person obtaining
a copy of this software and associated documentation files (the
"Software"), to deal in the Software without restriction, including
without limitation the rights to use, copy, modify, merge, publish,
distribute, sublicense, and/or sell copies of the Software, and to
permit persons to whom the Software is furnished to do so, subject to
the following conditions:

The above copyright notice and this permission notice shall be
included in all copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND,
EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT.
IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY
CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT,
TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE
SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```

### JetBrains.Annotations

```
MIT License

Copyright (c) 2016-2024 JetBrains s.r.o.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### UMMBridge

```
MIT License

Copyright (c) 2026 HitMargin

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

### Microsoft.Cci.Pdb (MS-PL)

Applies to `Microsoft.Cci.Pdb` inside the shipped `Mono.Cecil.Pdb.dll` and inside `0Harmony.dll`.

```
Microsoft Public License (Ms-PL)

This license governs use of the accompanying software. If you use the software, you accept this license. If you do not accept the license, do not use the software.

1. Definitions

The terms "reproduce," "reproduction," "derivative works," and "distribution" have the same meaning here as under U.S. copyright law.

A "contribution" is the original software, or any additions or changes to the software.

A "contributor" is any person that distributes its contribution under this license.

"Licensed patents" are a contributor's patent claims that read directly on its contribution.

2. Grant of Rights

(A) Copyright Grant- Subject to the terms of this license, including the license conditions and limitations in section 3, each contributor grants you a non-exclusive, worldwide, royalty-free copyright license to reproduce its contribution, prepare derivative works of its contribution, and distribute its contribution or any derivative works that you create.

(B) Patent Grant- Subject to the terms of this license, including the license conditions and limitations in section 3, each contributor grants you a non-exclusive, worldwide, royalty-free license under its licensed patents to make, have made, use, sell, offer for sale, import, and/or otherwise dispose of its contribution in the software or derivative works of the contribution in the software.

3. Conditions and Limitations

(A) No Trademark License- This license does not grant you rights to use any contributors' name, logo, or trademarks.

(B) If you bring a patent claim against any contributor over patents that you claim are infringed by the software, your patent license from such contributor to the software ends automatically.

(C) If you distribute any portion of the software, you must retain all copyright, patent, trademark, and attribution notices that are present in the software.

(D) If you distribute any portion of the software in source code form, you may do so only under this license by including a complete copy of this license with your distribution. If you distribute any portion of the software in compiled or object code form, you may only do so under a license that complies with this license.

(E) The software is licensed "as-is." You bear the risk of using it. The contributors give no express warranties, guarantees or conditions. You may have additional consumer rights under your local laws which this license cannot change. To the extent permitted under your local laws, the contributors exclude the implied warranties of merchantability, fitness for a particular purpose and non-infringement.
```

### Unity Doorstop (LGPL-2.1)

The full text is in `DOORSTOP-LICENSE` next to this file.
