using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;

namespace Celestine;

/// <summary>
/// AdofaiTweaks names an async key only after it is pressed in the session ("43(Unknown)" until then); its unknown names
/// are asked of the game's mapper. KeyboardChatterBlocker names async keys from its own table of Windows virtual-key codes, but on macOS the game's async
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
        // AdofaiTweaks names an async key only once it is pressed this session, and "Unknown" until then.
        // Not AccessTools.Method("Type:Name"): it lists all 30,000 game types when the mod isn't installed.
        var types = new UmmBridge.LoadedTypes();
        MethodInfo? Method(string type, string name) => types.Find(type) is { } t ? AccessTools.Method(t, name) : null;
        if (Method("AdofaiTweaks.Utils.SkyHookUtils", "GetLabel") is { } at)
            try { h.Patch(at, postfix: new HarmonyMethod(typeof(KeyNames), nameof(AtLabel))); }
            catch (Exception e) { log.Error("menu: could not fix AdofaiTweaks' key names", e); }
        var init = Method("KeyboardChatterBlocker.Main", "InitializeKeyLabelDict");
        if (init == null) return;
        try
        {
            h.Patch(init, postfix: new HarmonyMethod(typeof(KeyNames), nameof(Refill)));
            if (Method("KeyboardChatterBlocker.Main", "OnGUI") is { } gui) h.Patch(gui, transpiler: new HarmonyMethod(typeof(KeyNames), nameof(NameOnly)));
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

    internal static void AtLabel(ushort code, ref string __result)
    {
        if (__result == "Unknown" && Name(code) is { } name) __result = name;
    }

    static MethodInfo? _map;
    static readonly object[] Arg = new object[1];

    /// <summary>The game's name for a native key code (a modifier's where the mapper has none), or null.</summary>
    static string? Name(int k)
    {
        _map ??= AccessTools.Method("SkyHook.SkyHookKeyMapper:NativeKeyCodeToKeyLabel");
        string? name = null;
        if (_map != null) { Arg[0] = (ushort)k; name = _map.Invoke(null, Arg)?.ToString(); }
        return name is null or "Unknown" or "IgnoredInternal" ? k is >= 224 and < 232 ? Modifiers[k - 224] : null : name;
    }

    internal static void Refill()
    {
        if (AccessTools.Field("KeyboardChatterBlocker.Main:keyLabels")?.GetValue(null) is not IDictionary<ushort, string> labels) return;
        if (AccessTools.Method("SkyHook.SkyHookKeyMapper:NativeKeyCodeToKeyLabel") == null) return;
        labels.Clear(); // a code the game can't name reads "Unknown", not a Windows key's name
        for (int k = 0; k < 256; k++)
            if (Name(k) is { } name) labels[(ushort)k] = name;
    }
}
