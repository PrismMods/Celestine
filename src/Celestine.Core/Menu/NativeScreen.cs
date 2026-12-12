using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Newtonsoft.Json;
using UnityEngine;

namespace Celestine;

/// <summary>
/// The loading screen as layers macOS draws over the game's window (native/celestine_screen.m): its bar moves and its
/// details open while a mod holds the main thread, when Unity can draw nothing and gets no key. Main thread only.
/// Elsewhere the loading screen draws itself.
/// </summary>
internal static class NativeScreen
{
    delegate int SetFn(byte[] json);
    delegate void BarFn(float[] keys, int count, double step);
    delegate void AlphaFn(float alpha);
    delegate void VoidFn();
    delegate int IntFn();
    delegate void LogoFn(byte[] rgba, int w, int h);
    delegate void FontFn(int bold, byte[] path);
    static SetFn _set = null!;
    static BarFn _bar = null!;
    static AlphaFn _alpha = null!;
    static VoidFn _tab = null!;
    static VoidFn? _hide;
    static IntFn _open = null!;
    static string? _last;

    [DllImport("libSystem.B.dylib")] static extern IntPtr dlopen(string path, int mode);
    [DllImport("libSystem.B.dylib")] static extern IntPtr dlsym(IntPtr handle, string name);

    /// <summary>False when the screen can't be drawn natively: not macOS, or no library beside Celestine.</summary>
    internal static bool Load(string loaderDir, ILog log)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return false;
        if (_hide != null) return true;
        var path = Path.Combine(loaderDir, "libcelestine_screen.dylib");
        var h = dlopen(path, 2 /* RTLD_NOW */);
        if (h == IntPtr.Zero) { log.Warn($"loading screen: {path} did not load; the screen stands still while a mod loads"); return false; }
        T Fn<T>(string name) where T : Delegate
        {
            var p = dlsym(h, "celestine_screen_" + name);
            return p != IntPtr.Zero ? Marshal.GetDelegateForFunctionPointer<T>(p) : throw new EntryPointNotFoundException(name);
        }
        _set = Fn<SetFn>("set");
        _bar = Fn<BarFn>("bar");
        _alpha = Fn<AlphaFn>("alpha");
        _tab = Fn<VoidFn>("tab");
        _open = Fn<IntFn>("open");
        var font = Fn<FontFn>("font");
        font(0, Utf8(Path.Combine(loaderDir, "Fonts", "SUIT-Regular.ttf")));
        font(1, Utf8(Path.Combine(loaderDir, "Fonts", "SUIT-Bold.ttf")));
        if (MenuStyles.WordmarkPixels() is var (rgba, w, ht)) Fn<LogoFn>("logo")(rgba, w, ht);
        _hide = Fn<VoidFn>("hide");
        return true;
    }

    static byte[] Utf8(string s) => Encoding.UTF8.GetBytes(s + "\0");

    /// <summary>Shows <paramref name="scene"/>. False: there is no window to draw on.</summary>
    internal static bool Show(string scene)
    {
        if (scene == _last) return true;
        _last = scene;
        return _set(Utf8(scene)) != 0;
    }

    /// <summary>Plays <paramref name="m"/> on the bar from now on.</summary>
    internal static void Play(BarMotion m) => _bar(m.Keys, m.Keys.Length, BarMotion.Step);
    internal static void Alpha(float a) => _alpha(a);
    /// <summary>Whether the details are open, or opening. Tab turns them by itself.</summary>
    internal static bool DetailsOpen => _open() != 0;
    /// <summary>The game got a Tab press.</summary>
    internal static void Tab() => _tab();
    internal static void Hide() { _last = null; _hide?.Invoke(); }

    /// <summary>
    /// What <see cref="Show"/> takes. Each item has its place with the details closed and open, and how visible it is in
    /// each (<c>ca</c>, <c>oa</c>); all in pixels from the top left, those of the details from their view's.
    /// </summary>
    internal sealed class Scene : IDisposable
    {
        readonly StringWriter _text = new(CultureInfo.InvariantCulture);
        readonly JsonTextWriter _w;

        internal Scene(float width, float ms, bool open, bool force, (Rect C, Rect O) bar, Color barColor, (Rect C, Rect O) view)
        {
            _w = new JsonTextWriter(_text) { Culture = CultureInfo.InvariantCulture };
            _w.WriteStartObject();
            Put("w", width); Put("ms", ms); Put("open", open); Put("force", force);
            _w.WritePropertyName("bar"); _w.WriteStartObject(); Places(bar.C, bar.O); Tint(barColor); _w.WriteEndObject();
            _w.WritePropertyName("clip"); _w.WriteStartObject(); Places(view.C, view.O); _w.WriteEndObject();
            _w.WritePropertyName("items"); _w.WriteStartArray();
        }

        void Put(string name, object value) { _w.WritePropertyName(name); _w.WriteValue(value); }
        void Places(Rect c, Rect o)
        {
            foreach (var (name, r) in new[] { ("c", c), ("o", o) })
            {
                _w.WritePropertyName(name); _w.WriteStartArray();
                _w.WriteValue(r.x); _w.WriteValue(r.y); _w.WriteValue(r.width); _w.WriteValue(r.height);
                _w.WriteEndArray();
            }
        }
        void Tint(Color c)
        {
            _w.WritePropertyName("col"); _w.WriteStartArray();
            _w.WriteValue(c.r); _w.WriteValue(c.g); _w.WriteValue(c.b); _w.WriteValue(c.a);
            _w.WriteEndArray();
        }
        void Start(string kind, Rect c, Rect o, float ca, float oa, bool details)
        {
            _w.WriteStartObject();
            Put("k", kind); Places(c, o); Put("ca", ca); Put("oa", oa);
            if (details) Put("d", true);
        }

        internal void Logo(Rect c, Rect o) { Start("logo", c, o, 0.95f, 0.95f, false); _w.WriteEndObject(); }

        /// <summary>A filled box, or with <paramref name="line"/> only its outline.</summary>
        internal void Box(Rect c, Rect o, Color col, float radius, float line = 0, float ca = 1, float oa = 1, bool details = false)
        {
            Start("box", c, o, ca, oa, details); Tint(col); Put("r", radius); Put("lw", line); _w.WriteEndObject();
        }

        /// <param name="align">0 left, 1 centre, 2 right.</param>
        internal void Text(Rect c, Rect o, string text, float size, Color col, bool bold = false, bool middle = true, int align = 0, float ca = 1, float oa = 1, bool details = false, bool cut = false)
        {
            if (text.Length == 0) return;
            Start("text", c, o, ca, oa, details); Tint(col);
            Put("s", text); Put("size", size); Put("bold", bold); Put("mid", middle); Put("al", align); Put("cut", cut);
            _w.WriteEndObject();
        }

        internal string Json() { _w.WriteEndArray(); _w.WriteEndObject(); _w.Flush(); return _text.ToString(); }
        public void Dispose() => _w.Close();
    }
}
