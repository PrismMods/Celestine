using System;
using System.Reflection;
using System.Runtime.InteropServices;
using HarmonyLib;
using UnityEngine;

namespace Celestine;

internal enum CursorKind { Arrow, Hand, Text, ResizeX, ResizeY, ResizeNwSe, ResizeNeSw }

/// <summary>
/// The system's own cursors over the menu: a hand on what clicks, an I-beam in text fields, resize arrows on the window's
/// edges and the list's divider. Unity's player only offers texture cursors, so this asks the OS (NSCursor on macOS,
/// SetCursor on Windows), on every repaint while wanted: the player sets its arrow back as the mouse moves.
/// </summary>
internal static class Cursors
{
    static CursorKind _want, _shown;
    static bool _broken;
    static Func<Rect>? _visible; // GUIClip.visibleRect: a control scrolled out of view does not count

    /// <summary>Starts a repaint's search; the controls drawn after it say what is under the mouse.</summary>
    public static void Begin() => _want = CursorKind.Arrow;

    /// <summary>On a repaint, <paramref name="kind"/> if the mouse is over <paramref name="r"/> (in the current GUI clip).</summary>
    public static void Hover(Rect r, CursorKind kind)
    {
        var e = Event.current;
        if (e == null || e.type != EventType.Repaint || !GUI.enabled || !r.Contains(e.mousePosition)) return;
        if (_visible != null && !_visible().Contains(e.mousePosition)) return;
        _want = kind;
    }

    /// <summary>Overrides what the controls said: a drag or the window's edges.</summary>
    public static void Want(CursorKind kind) => _want = kind;

    /// <summary>Shows the cursor found, or the arrow once the menu closes.</summary>
    public static void Apply(bool menuOpen)
    {
        var k = menuOpen ? _want : CursorKind.Arrow;
        if (_broken || k == CursorKind.Arrow && _shown == CursorKind.Arrow) return;
        try { Set(k); _shown = k; }
        catch (Exception) { _broken = true; } // no AppKit or user32: the player's cursor, as before
    }

    public static void Install(Harmony h, ILog log)
    {
        try
        {
            if (AccessTools.PropertyGetter(new UmmBridge.LoadedTypes().Find("UnityEngine.GUIClip"), "visibleRect") is { } g)
                _visible = (Func<Rect>)Delegate.CreateDelegate(typeof(Func<Rect>), g);
            var L = typeof(GUILayout);
            h.Patch(AccessTools.Method(L, "DoButton"), postfix: new HarmonyMethod(typeof(Cursors), nameof(Clickable)));
            h.Patch(AccessTools.Method(L, "DoToggle"), postfix: new HarmonyMethod(typeof(Cursors), nameof(Clickable)));
            h.Patch(AccessTools.Method(L, "DoTextField"), postfix: new HarmonyMethod(typeof(Cursors), nameof(Typable)));
        }
        catch (Exception e) { log.Error("menu: could not watch controls for the cursor", e); }
    }

    // A control the page hooks hid drew nothing: its last rect is another control's.
    static void Clickable(bool __runOriginal) { if (__runOriginal) Hover(GUILayoutUtility.GetLastRect(), CursorKind.Hand); }
    static void Typable(bool __runOriginal) { if (__runOriginal) Hover(GUILayoutUtility.GetLastRect(), CursorKind.Text); }

    static void Set(CursorKind k)
    {
        if (Application.platform == RuntimePlatform.OSXPlayer) Mac(k);
        else if (Application.platform == RuntimePlatform.WindowsPlayer) Win(k);
    }

    // ---- macOS: [[NSCursor <name>] set] ----
    const string ObjC = "/usr/lib/libobjc.A.dylib";
    [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
    [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
    [DllImport(ObjC)] static extern IntPtr class_getClassMethod(IntPtr cls, IntPtr sel);
    [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr receiver, IntPtr sel);
    static readonly IntPtr[] _mac = new IntPtr[7];

    static void Mac(CursorKind k)
    {
        var c = _mac[(int)k];
        if (c == IntPtr.Zero)
        {
            var cls = objc_getClass("NSCursor");
            // The diagonal ones are AppKit's own window-corner cursors, not public API: a plain arrow pair where missing.
            var names = k switch
            {
                CursorKind.Hand => new[] { "pointingHandCursor" },
                CursorKind.Text => new[] { "IBeamCursor" },
                CursorKind.ResizeX => new[] { "resizeLeftRightCursor" },
                CursorKind.ResizeY => new[] { "resizeUpDownCursor" },
                CursorKind.ResizeNwSe => new[] { "_windowResizeNorthWestSouthEastCursor", "resizeLeftRightCursor" },
                CursorKind.ResizeNeSw => new[] { "_windowResizeNorthEastSouthWestCursor", "resizeLeftRightCursor" },
                _ => new[] { "arrowCursor" },
            };
            foreach (var n in names)
            {
                var sel = sel_registerName(n);
                if (class_getClassMethod(cls, sel) != IntPtr.Zero) { c = Send(cls, sel); break; }
            }
            if (c == IntPtr.Zero) return;
            _mac[(int)k] = c;
        }
        Send(c, sel_registerName("set"));
    }

    // ---- Windows: SetCursor(LoadCursor(NULL, IDC_*)) ----
    [DllImport("user32.dll")] static extern IntPtr LoadCursor(IntPtr instance, IntPtr name);
    [DllImport("user32.dll")] static extern IntPtr SetCursor(IntPtr cursor);

    static void Win(CursorKind k) => SetCursor(LoadCursor(IntPtr.Zero, (IntPtr)(k switch
    {
        CursorKind.Hand => 32649, CursorKind.Text => 32513, CursorKind.ResizeX => 32644, CursorKind.ResizeY => 32645,
        CursorKind.ResizeNwSe => 32642, CursorKind.ResizeNeSw => 32643, _ => 32512,
    })));
}
