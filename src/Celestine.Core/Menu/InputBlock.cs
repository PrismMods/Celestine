using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace Celestine;

/// <summary>
/// Keeps keys and clicks from reaching the game while the menu is open. ADOFAI reads input three ways, and each is
/// cut off: Unity's legacy <see cref="Input"/> (the keyboard, the mouse, and the game's own UI through the
/// EventSystem), <c>RDInput</c> (its actions, controllers through Rewired included), and the async keyboard hook,
/// whose queue <c>scrController.UpdateInput</c> drains. The menu itself reads IMGUI events, which none of this
/// touches. Installed when Assembly-CSharp loads, before game code is compiled, so no caller has inlined
/// an unpatched copy.
/// </summary>
internal static class InputBlock
{
    static volatile bool _on;
    static Action? _clearAsync;

    static volatile bool _screen;
    static volatile bool _card;
    internal static bool BlocksKeys => _on || _screen;
    internal static bool BlocksMouse => BlocksKeys || _card;

    /// <summary>
    /// The pointer is over the diagnosis notice: a click on it is not the game's. Mouse only: the card isn't modal, and
    /// may pop up mid-level under a parked pointer, so the keys keep playing. Set by the menu as the pointer moves.
    /// </summary>
    internal static bool Card
    {
        get => _card;
        set => _card = value;
    }

    /// <summary>The loading screen is up: the game gets no input, as while the menu is open.</summary>
    internal static bool Screen
    {
        get => _screen;
        set { _screen = value; try { _clearAsync?.Invoke(); } catch { } }
    }

    internal static bool On
    {
        get => _on;
        set
        {
            _on = value;
            // Keys pressed while the menu was open never reach the game, not even from the async queue.
            try { _clearAsync?.Invoke(); } catch { }
        }
    }

    internal static void Install(Harmony harmony, Assembly acs, ILog log)
    {
        int n = 0;
        void Patch(MethodBase? m, string prefix)
        {
            if (m == null) return;
            try { harmony.Patch(m, prefix: new HarmonyMethod(typeof(InputBlock), prefix)); n++; }
            catch (Exception e) { log.Warn($"input block: could not patch {m.DeclaringType?.Name}.{m.Name}: {e.Message}"); }
        }

        foreach (var m in typeof(Input).GetMethods(BindingFlags.Public | BindingFlags.Static))
        {
            var r = m.ReturnType;
            if (m.Name is "GetKey" or "GetKeyDown" or "GetKeyUp"
                    or "GetButton" or "GetButtonDown" or "GetButtonUp" or "get_anyKey" or "get_anyKeyDown" && r == typeof(bool))
                Patch(m, nameof(False));
            else if (m.Name is "GetMouseButton" or "GetMouseButtonDown" or "GetMouseButtonUp" && r == typeof(bool)) Patch(m, nameof(NoClick));
            else if (m.Name is "GetAxis" or "GetAxisRaw" && r == typeof(float)) Patch(m, nameof(Zero));
            else if (m.Name == "get_mouseScrollDelta" && r == typeof(Vector2)) Patch(m, nameof(NoScroll));
            else if (m.Name == "get_inputString" && r == typeof(string)) Patch(m, nameof(NoText));
        }

        var rd = acs.GetType("RDInput");
        Patch(AccessTools.DeclaredMethod(rd, "GetState"), nameof(False));
        Patch(AccessTools.DeclaredMethod(rd, "GetMain"), nameof(ZeroInt));
        Patch(AccessTools.DeclaredMethod(rd, "GetStateKeys"), nameof(Skip));

        var clear = AccessTools.DeclaredMethod(acs.GetType("AsyncInputManager"), "ClearKeys", Type.EmptyTypes);
        if (clear != null) _clearAsync = (Action)Delegate.CreateDelegate(typeof(Action), clear);
        Patch(AccessTools.DeclaredMethod(acs.GetType("scrController"), "UpdateInput", Type.EmptyTypes), nameof(SkipAsync));

        log.Info($"input block: {n} methods patched");
    }

    // Prefixes: when blocked, answer "nothing pressed" and skip the original.
    static bool False(ref bool __result) { if (!BlocksKeys) return true; __result = false; return false; }
    static bool Zero(ref float __result) { if (!BlocksKeys) return true; __result = 0f; return false; }
    static bool ZeroInt(ref int __result) { if (!BlocksKeys) return true; __result = 0; return false; }
    static bool NoClick(ref bool __result) { if (!BlocksMouse) return true; __result = false; return false; }
    static bool NoScroll(ref Vector2 __result) { if (!BlocksMouse) return true; __result = Vector2.zero; return false; }
    static bool NoText(ref string __result) { if (!BlocksKeys) return true; __result = ""; return false; }
    static bool Skip() => !BlocksKeys;

    static bool SkipAsync()
    {
        if (!BlocksKeys) return true;
        try { _clearAsync?.Invoke(); } catch { }
        return false;
    }
}
