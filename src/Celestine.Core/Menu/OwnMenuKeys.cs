using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Celestine;

/// <summary>
/// Which key opens a mod's own window (an ML mod's uGUI menu, Quartz's on Ctrl + K), learned by watching: the same
/// key turned one of the mod's canvases on or off twice in a row, each within a few frames of the press. Kept in
/// celestine/Settings/own-menu-keys.txt, one tab-separated "mod id, key, canvas name" line per mod; the canvas is
/// what the menu's Open button shows.
/// </summary>
internal sealed class OwnMenuKeys
{
    const int Window = 3; // frames: a mod may act on the key in its Update before ours, after it, or next frame

    readonly string _file;
    readonly Dictionary<string, string> _learned = new();
    readonly Dictionary<string, string> _canvasNames = new(); // mod -> the name of the canvas its key toggles
    readonly Dictionary<int, string?> _lastKey = new(); // canvas -> the key that last turned it on or off
    string? _key;
    int _keyFrame = int.MinValue / 2;

    public OwnMenuKeys(string file)
    {
        _file = file;
        try
        {
            if (!File.Exists(file)) return;
            foreach (var line in File.ReadAllLines(file))
                if (line.Split(new[] { '\t' }) is { Length: 2 or 3 } p && p[0].Length > 0 && p[1].Length > 0)
                {
                    _learned[p[0]] = p[1];
                    if (p.Length == 3 && p[2].Length > 0) _canvasNames[p[0]] = p[2];
                }
        }
        catch (IOException) { }
    }

    public string? For(string modId) => _learned.TryGetValue(modId, out var k) ? k : null;

    public void KeyDown(string key, int frame) { _key = key; _keyFrame = frame; }

    // The press as read, named only if a canvas follows it: most presses are hits, and a name is garbage.
    (KeyCode Key, bool Ctrl, bool Alt, bool Shift, bool Cmd) _press;

    void KeyDown(KeyCode key, bool alt, int frame)
    {
        _press = (key, Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl), alt,
            Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift), Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand));
        _key = null;
        _keyFrame = frame;
    }

    /// <summary>Canvas <paramref name="canvas"/> of mod <paramref name="modId"/> turned on or off in <paramref name="frame"/>.</summary>
    public void Changed(int canvas, string modId, int frame, string? canvasName = null)
    {
        var key = frame - _keyFrame <= Window ? _key ??= Describe(_press.Key, _press.Ctrl, _press.Alt, _press.Shift, _press.Cmd, Mac) : null;
        var pair = key != null && _lastKey.TryGetValue(canvas, out var before) && before == key;
        _lastKey[canvas] = pair ? null : key; // a pair is used up: two more presses confirm again
        if (!pair) return;
        var changed = For(modId) != key;
        _learned[modId] = key!;
        if (!string.IsNullOrEmpty(canvasName) && CanvasName(modId) != canvasName) { _canvasNames[modId] = canvasName!; changed = true; }
        if (!changed) return;
        try { AtomicFile.WriteAllText(_file, string.Concat(_learned.Select(kv => $"{kv.Key}\t{kv.Value}" + (_canvasNames.TryGetValue(kv.Key, out var n) ? $"\t{n}" : "") + "\n"))); }
        catch (IOException) { }
    }

    public string? CanvasName(string modId) => _canvasNames.TryGetValue(modId, out var n) ? n : null;

    /// <summary>The canvas mod <paramref name="modId"/>'s key toggles, if it is loaded now: the learned one by name, else the mod's only canvas.</summary>
    public Behaviour? MenuOf(string modId)
    {
        if (For(modId) == null) return null;
        var name = CanvasName(modId);
        Behaviour? only = null; int count = 0;
        foreach (var c in _canvases)
        {
            if (c.Mod != modId || c.Canvas == null) continue;
            if (name != null && c.Canvas.name == name) return c.Canvas;
            only = c.Canvas; count++;
        }
        return name == null && count == 1 ? only : null;
    }

    /// <summary>Shows a mod's menu canvas: the canvas enabled and every object above it active.</summary>
    public static void Show(Behaviour canvas)
    {
        canvas.enabled = true;
        for (var t = canvas.transform; t != null; t = t.parent)
            if (!t.gameObject.activeSelf) t.gameObject.SetActive(true);
    }

    public static string Describe(KeyCode key, bool ctrl, bool alt, bool shift, bool cmd, bool mac = false)
    {
        var name = key.ToString();
        if (name.StartsWith("Alpha", StringComparison.Ordinal) && name.Length == 6) name = name.Substring(5);
        return (ctrl ? "Ctrl + " : "") + (alt ? mac ? "Option + " : "Alt + " : "") + (shift ? "Shift + " : "") + (cmd ? "Cmd + " : "") + name;
    }

    /// <summary>The mod that <paramref name="start"/> belongs to: a mod's own, or loaded from one (Quartz.Bootstrap loads Quartz).</summary>
    public static string? Owner<T>(T start, Func<T, string?> modOf, Func<T, IEnumerable<T>> loadedBy) where T : notnull
    {
        var seen = new HashSet<T>();
        var todo = new List<T> { start }; // not Queue: see Diagnosis._notices
        for (int i = 0; i < todo.Count; i++)
        {
            var a = todo[i];
            if (!seen.Add(a)) continue;
            if (modOf(a) is { } id) return id;
            todo.AddRange(loadedBy(a));
        }
        return null;
    }

    // ---- who loaded what: the assemblies on the stack when each one loaded ----
    static readonly Dictionary<Assembly, Assembly[]> LoadedBy = new();

    /// <summary>From startup, before mods load.</summary>
    public static void TrackLoads() => AppDomain.CurrentDomain.AssemblyLoad += (_, e) =>
    {
        try
        {
            var by = new StackTrace().GetFrames()?.Select(f => f.GetMethod()?.DeclaringType?.Assembly)
                .Where(a => a != null && a != e.LoadedAssembly).Distinct().ToArray();
            if (by is { Length: > 0 }) lock (LoadedBy) LoadedBy[e.LoadedAssembly] = by!;
        }
        catch (Exception) { } // never break a load over this
    };

    static IEnumerable<Assembly> Parents(Assembly a) { lock (LoadedBy) return LoadedBy.TryGetValue(a, out var p) ? p : Array.Empty<Assembly>(); }

    /// <summary>A mod's assembly and those its code loaded (Quartz.Bootstrap's is Quartz itself).</summary>
    public static IEnumerable<Assembly> AssembliesOf(Assembly mod) =>
        AppDomain.CurrentDomain.GetAssemblies().Where(a => !Shared(a) && Owner(a, x => x == mod ? "" : null, Parents) != null);

    // ---- watching ----
    static readonly KeyCode[] Watched = ((KeyCode[])Enum.GetValues(typeof(KeyCode)))
        .Where(k => k > KeyCode.None && k < KeyCode.Mouse0 && k is not (KeyCode.LeftControl or KeyCode.RightControl or KeyCode.LeftAlt
            or KeyCode.RightAlt or KeyCode.LeftShift or KeyCode.RightShift or KeyCode.LeftCommand or KeyCode.RightCommand))
        .Distinct().ToArray();

    readonly List<(Behaviour Canvas, int Id, string Mod, bool On)> _canvases = new(); // Canvases; typed Behaviour so tests load this class without UIModule
    readonly HashSet<int> _checked = new();
    float _nextScan;

    /// <summary>
    /// Once a frame. Scans for new canvases every ten seconds; a root canvas belongs to the mod whose assembly owns a
    /// component on it, above it or under it.
    /// </summary>
    public void Tick(Func<IReadOnlyDictionary<Assembly, string>> mods)
    {
        int frame = Time.frameCount;
        if (Time.unscaledTime >= _nextScan) { _nextScan = Time.unscaledTime + 10f; Scan(mods()); }
        if (_canvases.Count == 0) return; // no mod window for a key to open
        if (Input.anyKeyDown)
            foreach (var k in Watched)
                if (Input.GetKeyDown(k)) { KeyDown(k, Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt), frame); break; }
        if (MacOptionKey() is { } mk) KeyDown(mk, true, frame);
        for (int i = _canvases.Count - 1; i >= 0; i--)
        {
            var c = _canvases[i];
            if (c.Canvas == null) { _canvases.RemoveAt(i); continue; }
            var on = c.Canvas.isActiveAndEnabled;
            if (on == c.On) continue;
            _canvases[i] = (c.Canvas, c.Id, c.Mod, on);
            Changed(c.Id, c.Mod, frame, c.Canvas.name);
        }
    }

    static readonly Dictionary<Assembly, bool> SharedCache = new();

    // The game's and Unity's own: loaded once while some mod's code ran, they still belong to no mod.
    static bool Shared(Assembly a)
    {
        if (SharedCache.TryGetValue(a, out var known)) return known;
        var n = a.GetName().Name ?? "";
        return SharedCache[a] = n.StartsWith("UnityEngine", StringComparison.Ordinal) || n.StartsWith("Unity.", StringComparison.Ordinal)
            || n.StartsWith("System", StringComparison.Ordinal) || n.StartsWith("Mono.", StringComparison.Ordinal)
            || n is "mscorlib" or "netstandard" or "Assembly-CSharp" or "Assembly-CSharp-firstpass";
    }

    // macOS: while Option is held Unity reports no letter's keydown (Option+K types ˚), nor does IMGUI, so Quartz's
    // Option + K went unseen. Under Option the letters and digits are read from the window server instead.
    [DllImport("/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices", EntryPoint = "CGEventSourceKeyState")]
    [return: MarshalAs(UnmanagedType.I1)] // a C bool, one byte
    static extern bool MacKeyState(int source, ushort virtualKey); // source 1: the HID system state (0, the combined session state, read synthetic Option+K as A)

    // KeyCode, then the Mac virtual key (kVK_ANSI_*).
    static readonly (KeyCode Key, ushort Mac)[] MacKeys =
    {
        (KeyCode.A, 0x00), (KeyCode.S, 0x01), (KeyCode.D, 0x02), (KeyCode.F, 0x03), (KeyCode.H, 0x04), (KeyCode.G, 0x05),
        (KeyCode.Z, 0x06), (KeyCode.X, 0x07), (KeyCode.C, 0x08), (KeyCode.V, 0x09), (KeyCode.B, 0x0B), (KeyCode.Q, 0x0C),
        (KeyCode.W, 0x0D), (KeyCode.E, 0x0E), (KeyCode.R, 0x0F), (KeyCode.Y, 0x10), (KeyCode.T, 0x11), (KeyCode.Alpha1, 0x12),
        (KeyCode.Alpha2, 0x13), (KeyCode.Alpha3, 0x14), (KeyCode.Alpha4, 0x15), (KeyCode.Alpha6, 0x16), (KeyCode.Alpha5, 0x17),
        (KeyCode.Alpha9, 0x19), (KeyCode.Alpha7, 0x1A), (KeyCode.Alpha8, 0x1C), (KeyCode.Alpha0, 0x1D), (KeyCode.O, 0x1F),
        (KeyCode.U, 0x20), (KeyCode.I, 0x22), (KeyCode.P, 0x23), (KeyCode.L, 0x25), (KeyCode.J, 0x26), (KeyCode.K, 0x28),
        (KeyCode.N, 0x2D), (KeyCode.M, 0x2E),
    };
    static bool Mac => Application.platform == RuntimePlatform.OSXPlayer; // a property: tests never call Unity
    readonly bool[] _macHeld = new bool[MacKeys.Length];

    KeyCode? MacOptionKey()
    {
        if (!Mac) return null;
        bool option = Input.GetKey(KeyCode.LeftAlt) || Input.GetKey(KeyCode.RightAlt) || MacKeyState(1, 0x3A) || MacKeyState(1, 0x3D);
        KeyCode? down = null;
        for (int i = 0; i < MacKeys.Length; i++)
        {
            var held = option && Application.isFocused && MacKeyState(1, MacKeys[i].Mac);
            if (held && !_macHeld[i]) down ??= MacKeys[i].Key;
            _macHeld[i] = held;
        }
        return down;
    }

    // Unity 2021 lacks FindObjectsInactive. Keep those types out of the
    // legacy JIT path, including when the modern call would be inlined.
    static readonly bool ModernSearch = typeof(UnityEngine.Object).Assembly.GetType("UnityEngine.FindObjectsInactive") != null;

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    static Canvas[] ModernCanvases() =>
        UnityEngine.Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None);

    void Scan(IReadOnlyDictionary<Assembly, string> mods)
    {
        if (mods.Count == 0) return;
        // Without FindObjectsByType, search everything loaded and keep what is in a scene: FindObjectsOfType(bool) is Unity 2020+.
        var canvases = ModernSearch ? ModernCanvases() : Resources.FindObjectsOfTypeAll<Canvas>();
        // Asked per component, thousands of times after a scene load, and that can be in the middle of a level.
        var owners = new Dictionary<Assembly, string?>();
        foreach (var c in canvases)
        {
            if (!_checked.Add(c.GetInstanceID())) continue;
            if (!c.gameObject.scene.IsValid()) continue; // an asset, not in a scene
            var up = c.transform.parent;
            if (up != null && up.GetComponentsInParent<Canvas>(true).Length > 0) continue; // a nested canvas: its root shows it
            string? mod = null;
            foreach (var b in c.GetComponentsInParent<MonoBehaviour>(true).Concat(c.GetComponentsInChildren<MonoBehaviour>(true)))
            {
                if (b == null) continue;
                var from = b.GetType().Assembly;
                if (Shared(from)) continue;
                if (!owners.TryGetValue(from, out mod)) owners[from] = mod = Owner(from, a => mods.TryGetValue(a, out var id) ? id : null, Parents);
                if (mod != null) break;
            }
            if (mod != null) _canvases.Add((c, c.GetInstanceID(), mod, c.isActiveAndEnabled));
        }
    }
}
