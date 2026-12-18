using System;
using System.Globalization;
using UnityEngine;

namespace Celestine;

/// <summary>
/// Celestine's colour control: R, G, B (and A) sliders, a swatch, and an editable hex field. Drawn for native Color
/// fields and, on mod pages, in place of a mod's own colour sliders.
/// </summary>
internal static class ColorControl
{
    /// <summary>
    /// Draws the control in the caller's horizontal group. <paramref name="hexText"/> is the caller's hex field text,
    /// kept across frames: typing updates the colour only once it parses, so partial text stays; a slider move rewrites
    /// it, keeping its case and '#'. Without <paramref name="alpha"/> there is no A row and A passes through unchanged.
    /// </summary>
    public static (Color Color, int ChangedChannel, bool HexTyped) Draw(MenuStyles s, Color c, bool alpha, ref string hexText)
    {
        // Every control is drawn every frame in the same order, so the hex field keeps keyboard focus.
        GUILayout.BeginVertical();
        var r = Channel(s, "R", c.r); var g = Channel(s, "G", c.g); var b = Channel(s, "B", c.b);
        var a = alpha ? Channel(s, "A", c.a) : c.a;
        GUILayout.EndVertical();
        var changed = r != c.r ? 0 : g != c.g ? 1 : b != c.b ? 2 : a != c.a ? 3 : -1;
        var nc = new Color(r, g, b, a);
        if (changed >= 0) hexText = Hex(nc, alpha, hexText.StartsWith("#", StringComparison.Ordinal), !HasLower(hexText));

        GUILayout.BeginVertical(GUILayout.Width(s.Px(100)));
        var old = GUI.color; GUI.color = nc;
        GUILayout.Box(GUIContent.none, s.Swatch);
        GUI.color = old;
        var typed = GUILayout.TextField(hexText, 9, s.Field);
        GUILayout.EndVertical();

        var hexTyped = typed != hexText;
        if (hexTyped)
        {
            hexText = typed;
            if (ParseHex(typed, alpha) is { } p)
                nc = new Color(p.r, p.g, p.b, alpha && typed.Trim().TrimStart(new[] { '#' }).Length == 8 ? p.a : nc.a);
        }
        return (nc, changed, hexTyped);
    }

    /// <summary>
    /// 6 or 8 hex digits (RRGGBB[AA]), with or without one leading '#', any case; null otherwise. A is 1 for 6 digits,
    /// and also when <paramref name="alpha"/> is false (8 digits still parse, their alpha is dropped).
    /// </summary>
    public static Color? ParseHex(string text, bool alpha)
    {
        var t = text.Trim();
        if (t.StartsWith("#", StringComparison.Ordinal)) t = t.Substring(1);
        if ((t.Length != 6 && t.Length != 8) ||
            !uint.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var v)) return null;
        if (t.Length == 6) v = (v << 8) | 0xFF;
        return new Color((v >> 24) / 255f, ((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, alpha ? (v & 255) / 255f : 1f);
    }

    /// <summary>RRGGBB, or RRGGBBAA with <paramref name="alpha"/>; channels clamped and rounded to 1/255.</summary>
    public static string Hex(Color c, bool alpha, bool hash, bool upper)
    {
        static int B(float x) => (int)Math.Round(Math.Min(Math.Max(x, 0f), 1f) * 255f, MidpointRounding.AwayFromZero);
        var f = upper ? "X2" : "x2";
        var hex = B(c.r).ToString(f, CultureInfo.InvariantCulture) + B(c.g).ToString(f, CultureInfo.InvariantCulture) +
                  B(c.b).ToString(f, CultureInfo.InvariantCulture) + (alpha ? B(c.a).ToString(f, CultureInfo.InvariantCulture) : "");
        return hash ? "#" + hex : hex;
    }

    internal static bool HasLower(string s)
    {
        foreach (var ch in s) if (ch >= 'a' && ch <= 'f') return true;
        return false;
    }

    static float Channel(MenuStyles s, string name, float v)
    {
        GUILayout.BeginHorizontal();
        GUILayout.Label(name, s.Value, GUILayout.Width(s.Px(16)));
        var nv = GUILayout.HorizontalSlider(v, 0f, 1f, s.Slider, s.Thumb);
        GUILayout.Label(Mathf.RoundToInt(v * 255).ToString(CultureInfo.InvariantCulture), s.Value, GUILayout.Width(s.Px(32)));
        GUILayout.EndHorizontal();
        return nv;
    }
}
