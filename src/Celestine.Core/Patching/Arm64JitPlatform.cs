using System;
using System.Reflection;
using System.Runtime.InteropServices;
using MonoMod.RuntimeDetour;
using MonoMod.RuntimeDetour.Platforms;

namespace Celestine;

// Stock DetourNativeARMPlatform builds the jump into a scratch buffer; libcelestine_jit writes it into MAP_JIT code.
// Same shape as MelonLoader's MacOSArm64NativeDetourPlatform (Apache-2.0), reimplemented.
sealed class Arm64JitPlatform : IDetourNativePlatform
{
    readonly IDetourNativePlatform inner = new DetourNativeARMPlatform();
    static readonly uint[] Sizes = (uint[])typeof(DetourNativeARMPlatform).GetField("DetourSizes", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

    delegate int WriteFn(IntPtr dst, IntPtr src, UIntPtr len);
    delegate int ProtFn(IntPtr p);
    readonly WriteFn jitWrite;
    readonly ProtFn regionProt;

    [DllImport("libSystem.B.dylib")] static extern IntPtr dlopen(string path, int mode);
    [DllImport("libSystem.B.dylib")] static extern IntPtr dlsym(IntPtr handle, string name);
    [DllImport("libSystem.B.dylib")] static extern IntPtr dlerror();

    public Arm64JitPlatform(string helperPath)
    {
        // Bind dlerror before dlopen: Mono's lazy P/Invoke binding runs its own dlsym, which would clear dlopen's error.
        dlerror();
        var h = dlopen(helperPath, 2 /* RTLD_NOW */);
        if (h == IntPtr.Zero) throw new DllNotFoundException(helperPath + ": " + Marshal.PtrToStringAnsi(dlerror()));
        jitWrite = Marshal.GetDelegateForFunctionPointer<WriteFn>(Sym(h, "celestine_jit_write"));
        regionProt = Marshal.GetDelegateForFunctionPointer<ProtFn>(Sym(h, "celestine_region_prot"));
    }

    static IntPtr Sym(IntPtr h, string name)
    {
        var p = dlsym(h, name);
        return p != IntPtr.Zero ? p : throw new EntryPointNotFoundException(name + ": " + Marshal.PtrToStringAnsi(dlerror()));
    }

    void Write(IntPtr dst, IntPtr src, uint len)
    {
        var prot = regionProt(dst);
        // Under W^X only MAP_JIT pages are rwx (protection 7, so max protection 7 too).
        if (prot != -1 && (prot & 0x707) == 0x707) { jitWrite(dst, src, (UIntPtr)len); return; }
        if (prot != -1 && (prot & 2) != 0)
        {
            var b = new byte[len];
            Marshal.Copy(src, b, 0, b.Length);
            Marshal.Copy(b, 0, dst, b.Length);
            return;
        }
        throw new InvalidOperationException("Celestine arm64 patching: 0x" + dst.ToString("x") + " is neither MAP_JIT nor writable (prot=0x" + prot.ToString("x") + ")");
    }

    public NativeDetourData Create(IntPtr from, IntPtr to, byte? type = null) => inner.Create(from, to, type);
    public void Free(NativeDetourData detour) => inner.Free(detour);

    public void Apply(NativeDetourData detour)
    {
        var buf = Marshal.AllocHGlobal((int)detour.Size);
        try
        {
            var scratch = detour;
            scratch.Method = buf;
            inner.Apply(scratch);
            Write(detour.Method, buf, detour.Size);
        }
        finally { Marshal.FreeHGlobal(buf); }
    }

    public void Copy(IntPtr src, IntPtr dst, byte type) => Write(dst, src, Sizes[type]);

    // Write() handles permissions and the icache itself.
    public void MakeWritable(IntPtr src, uint size) { }
    public void MakeExecutable(IntPtr src, uint size) { }
    public void MakeReadWriteExecutable(IntPtr src, uint size) { }
    public void FlushICache(IntPtr src, uint size) { }

    public IntPtr MemAlloc(uint size) => inner.MemAlloc(size);
    public void MemFree(IntPtr ptr) => inner.MemFree(ptr);
}
