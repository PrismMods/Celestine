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

    /// <summary>Two mods patch one game method in ways that can't both work. No-op until diagnosis is running; never throws.</summary>
    public static void Conflict(Type jalibSide, Type otherSide, MethodBase method)
    {
        try
        {
            if (Target is not { } d) return;
            string Id(Type t) => d.ModOf(t) ?? t.Assembly.GetName().Name ?? t.Name;
            d.Conflict(Id(jalibSide), Id(otherSide), $"{method.DeclaringType?.Name}.{method.Name}");
        }
        catch { }
    }
}
