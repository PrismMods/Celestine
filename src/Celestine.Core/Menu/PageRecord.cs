using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Celestine;

internal enum PageControl { Toggle, Button, Label, TextField, Slider, Space, BeginHorizontal, EndHorizontal, BeginVertical, EndVertical, FixedRect }

/// <summary>One control a mod drew. Value: "1"/"0" for a Toggle, an invariant float for a Slider, the text for a TextField, the pixels for a Space.</summary>
internal readonly record struct PageItem(PageControl Kind, string Text, string Value, int Depth, float Indent, float Min, float Max);

/// <summary>A frame's items as text: one item per line, tab-separated in field order.</summary>
internal static class PageRecord
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static string Format(IReadOnlyList<PageItem> items)
    {
        var sb = new StringBuilder();
        foreach (var i in items)
            sb.Append(i.Kind).Append('\t').Append(Esc(i.Text)).Append('\t').Append(Esc(i.Value)).Append('\t')
              .Append(i.Depth.ToString(Inv)).Append('\t').Append(i.Indent.ToString("R", Inv)).Append('\t')
              .Append(i.Min.ToString("R", Inv)).Append('\t').Append(i.Max.ToString("R", Inv)).Append('\n');
        return sb.ToString();
    }

    public static List<PageItem> Parse(string text)
    {
        var list = new List<PageItem>();
        foreach (var line in text.Split(new[] { '\n' }))
        {
            if (line.Length == 0) continue;
            var f = line.Split(new[] { '\t' });
            if (f.Length != 7) continue;
            list.Add(new PageItem((PageControl)Enum.Parse(typeof(PageControl), f[0]), Unesc(f[1]), Unesc(f[2]), int.Parse(f[3], Inv),
                float.Parse(f[4], Inv), float.Parse(f[5], Inv), float.Parse(f[6], Inv)));
        }
        return list;
    }

    static string Esc(string s) => s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\n", "\\n");

    static string Unesc(string s)
    {
        if (s.IndexOf('\\') < 0) return s;
        var sb = new StringBuilder();
        for (int i = 0; i < s.Length; i++)
        {
            if (s[i] == '\\' && i + 1 < s.Length)
            {
                var c = s[++i];
                sb.Append(c == 't' ? '\t' : c == 'n' ? '\n' : c);
            }
            else sb.Append(s[i]);
        }
        return sb.ToString();
    }
}
