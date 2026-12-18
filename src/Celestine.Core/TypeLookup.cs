using System;
using System.Reflection;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// Finds a type by its full name among the loaded assemblies, by asking each one for that name. Harmony's
/// <see cref="AccessTools.TypeByName"/> (and the "Type:Member" forms of AccessTools.Method and Field) do that too, but a
/// name no assembly has, such as a mod that isn't installed, makes them list every type of every assembly, the game's
/// included: about half a second per miss on the game's main thread.
/// </summary>
internal static class TypeLookup
{
    internal static Type? Find(string fullName)
    {
        foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            try { if (asm.GetType(fullName, false) is { } t) return t; }
            catch (Exception) { } // an assembly whose own references are missing; the type isn't one to find there
        }
        return null;
    }

    /// <summary>AccessTools.Method("Type:Name") without its scan: null when the type isn't loaded.</summary>
    internal static MethodInfo? Method(string type, string name) => Find(type) is { } t ? AccessTools.Method(t, name) : null;

    /// <summary>AccessTools.Field("Type:Name") without its scan: null when the type isn't loaded.</summary>
    internal static FieldInfo? Field(string type, string name) => Find(type) is { } t ? AccessTools.Field(t, name) : null;
}
