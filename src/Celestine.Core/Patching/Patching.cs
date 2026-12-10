using System;
using System.IO;
using System.Runtime.InteropServices;
using MonoMod.RuntimeDetour;

namespace Celestine;

// Picks MonoMod's detour backend. Call before any Harmony use.
public static class Patching
{
    static readonly object Gate = new();

    // "stock" or "arm64-jit"; null before Init.
    public static string? Backend { get; private set; }

    public static void Init(ILog log) =>
        Init(log, Path.Combine(Path.GetDirectoryName(typeof(Patching).Assembly.Location)!, "libcelestine_jit.dylib"));

    internal static void Init(ILog log, string helperPath)
    {
        lock (Gate)
        {
            if (Backend != null) return;
            Backend = Pick(log, helperPath);
            log.Info("Patching backend: " + Backend);
        }
    }

    static string Pick(ILog log, string helperPath)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX) || RuntimeInformation.ProcessArchitecture != Architecture.Arm64) return "stock";
        try
        {
            // Stock MonoMod fails here with "mprotect returned EACCES"; must be set before the first detour.
            DetourHelper.Native = new Arm64JitPlatform(helperPath);
            return "arm64-jit";
        }
        catch (Exception e)
        {
            log.Error("Patching: arm64 JIT helper unavailable (" + e.Message + "); staying on stock MonoMod, patches will fail", e);
            return "stock";
        }
    }
}
