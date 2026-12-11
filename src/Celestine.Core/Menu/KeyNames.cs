using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// KeyboardChatterBlocker names async keys from its own table of Windows virtual-key codes, but on macOS the game's async
/// input (SkyHook) reports native key codes, so its key lists read "43(Unknown) 20(CapsLock) 65(A)" for Tab, Q and F8.
/// Its name table is refilled from the game's own mapper, <c>SkyHookKeyMapper.NativeKeyCodeToKeyLabel</c>, which is right
/// on every platform.
/// </summary>
internal static class KeyNames
{
    // On macOS the mapper leaves the modifiers unnamed; SkyHook reports them as HID usages 0xE0-0xE7.
    static readonly string[] Modifiers = { "LeftControl", "LeftShift", "LeftAlt", "LeftCommand", "RightControl", "RightShift", "RightAlt", "RightCommand" };

    public static void Install(Harmony h, ILog log)
    {
        var init = AccessTools.Method("KeyboardChatterBlocker.Main:InitializeKeyLabelDict");
        if (init == null) return;
        try
        {
            h.Patch(init, postfix: new HarmonyMethod(typeof(KeyNames), nameof(Refill)));
            if (AccessTools.Method("KeyboardChatterBlocker.Main:OnGUI") is { } gui) h.Patch(gui, transpiler: new HarmonyMethod(typeof(KeyNames), nameof(NameOnly)));
            Refill(); // it already ran when the mod loaded
        }
        catch (Exception e) { log.Error("menu: could not fix KeyboardChatterBlocker's key names", e); }
    }

    static readonly MethodInfo Concat4 = AccessTools.Method(typeof(string), nameof(string.Concat), new[] { typeof(string), typeof(string), typeof(string), typeof(string) });

    // Its key lists build each entry as code + "(" + name + ")"; Label keeps the name.
    static IEnumerable<CodeInstruction> NameOnly(IEnumerable<CodeInstruction> code)
    {
        foreach (var c in code)
        {
            if (c.Calls(Concat4)) c.operand = AccessTools.Method(typeof(KeyNames), nameof(Label));
            else if (c.Calls(ConcatN)) c.operand = AccessTools.Method(typeof(KeyNames), nameof(Labels));
            yield return c;
        }
    }

    /// <summary>"43", "(", "Tab", ")" reads "Tab"; any other four strings are joined as String.Concat would.</summary>
    internal static string Label(string a, string b, string c, string d) => b == "(" && d == ")" && ushort.TryParse(a, out _) ? c : a + b + c + d;

    static readonly MethodInfo ConcatN = AccessTools.Method(typeof(string), nameof(string.Concat), new[] { typeof(string[]) });

    /// <summary>A profile's list appends code + "(" + name + ")  " to what it has: the name and the gap are kept.</summary>
    internal static string Labels(string[] p) =>
        p.Length == 5 && p[2] == "(" && p[4] == ")  " && ushort.TryParse(p[1], out _) ? p[0] + p[3] + "  " : string.Concat(p);

    internal static void Refill()
    {
        if (AccessTools.Field("KeyboardChatterBlocker.Main:keyLabels")?.GetValue(null) is not IDictionary<ushort, string> labels) return;
        var map = AccessTools.Method("SkyHook.SkyHookKeyMapper:NativeKeyCodeToKeyLabel");
        if (map == null) return;
        labels.Clear(); // a code the game can't name reads "Unknown", not a Windows key's name
        var arg = new object[1];
        for (int k = 0; k < 256; k++)
        {
            arg[0] = (ushort)k;
            var name = map.Invoke(null, arg)?.ToString();
            if (name is null or "Unknown" or "IgnoredInternal") name = k is >= 224 and < 232 ? Modifiers[k - 224] : null;
            if (name != null) labels[(ushort)k] = name;
        }
    }
}
