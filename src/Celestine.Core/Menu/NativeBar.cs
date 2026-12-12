using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

namespace Celestine;

/// <summary>
/// The loading bar as a layer macOS draws over the game's window (native/celestine_bar.m): it keeps moving while a mod
/// holds the main thread, when Unity can draw nothing. Main thread only. Elsewhere the loading screen draws the bar itself.
/// </summary>
internal static class NativeBar
{
    delegate int PlaceFn(float x, float y, float w, float h, float alpha, float r, float g, float b);
    delegate void PlayFn(float[] keys, int count, double step);
    delegate void HideFn();
    static PlaceFn? _place;
    static PlayFn? _play;
    static HideFn? _hide;

    [DllImport("libSystem.B.dylib")] static extern IntPtr dlopen(string path, int mode);
    [DllImport("libSystem.B.dylib")] static extern IntPtr dlsym(IntPtr handle, string name);

    /// <summary>False when the bar can't be drawn natively: not macOS, or no library beside Celestine.</summary>
    internal static bool Load(string loaderDir, ILog log)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return false;
        if (_place != null) return true;
        var path = Path.Combine(loaderDir, "libcelestine_bar.dylib");
        var h = dlopen(path, 2 /* RTLD_NOW */);
        if (h == IntPtr.Zero) { log.Warn($"loading screen: {path} did not load; the bar stands still while a mod loads"); return false; }
        T Fn<T>(string name) where T : Delegate
        {
            var p = dlsym(h, name);
            return p != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(p) : throw new EntryPointNotFoundException(name);
        }
        _play = Fn<PlayFn>("celestine_bar_play");
        _hide = Fn<HideFn>("celestine_bar_hide");
        _place = Fn<PlaceFn>("celestine_bar_place");
        return true;
    }

    /// <summary>Puts the bar at <paramref name="r"/>, in parts of the window from its top left. False: there is no window to draw on.</summary>
    internal static bool Place(Rect r, Color c, float alpha) => _place!(r.x, r.y, r.width, r.height, alpha, c.r, c.g, c.b) != 0;

    /// <summary>Plays <paramref name="m"/> from now on.</summary>
    internal static void Play(BarMotion m) => _play!(m.Keys, m.Keys.Length, BarMotion.Step);

    internal static void Hide() => _hide?.Invoke();
}
