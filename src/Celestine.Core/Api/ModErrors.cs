using System;
using System.Reflection;

namespace Celestine;

/// <summary>Where a facade (UMM, Melon, native) reports an error a mod hit, so Celestine can name that mod to the player.</summary>
public static class ModErrors
{
    internal static Diagnosis? Target;

    /// <summary>No-op until diagnosis is running; never throws, so a facade can call it from any catch block.</summary>
    public static void Report(string modId, string text, Exception? e)
    {
        try { Target?.ModError(modId, text, e); } catch { }
    }

    /// <summary>
    /// Two mods patch one game method in ways that can't both work. Each side is a type's full name (null: unknown),
    /// named after its mod later, in Diagnosis.Pump on the main thread, or after <paramref name="jalibFallback"/> /
    /// <paramref name="otherFallback"/> when no mod declares it: cheap, so it can run inside HarmonyX's lock.
    /// No-op until diagnosis is running; never throws.
    /// </summary>
    public static void Conflict(string? jalibType, string jalibFallback, string? otherType, string otherFallback, MethodBase method)
    {
        try { Target?.Conflict((jalibType, jalibFallback), (otherType, otherFallback), method.DeclaringType is { } t ? t.Name + "." + method.Name : method.Name); }
        catch { }
    }
}
