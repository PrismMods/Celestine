using System;
using UnityEngine;

namespace Celestine;

/// <summary>
/// A dropdown: a button that shows the chosen option; a click opens the options in a list over everything, and a pick
/// calls back. One is open at a time. <see cref="Draw"/> draws the button where it stands; the list takes input in
/// <see cref="Input"/>, before the window, so nothing under it sees the click, and paints in <see cref="Paint"/>,
/// after it. A click outside, Esc or the wheel closes it, as does a frame that no longer draws its button.
/// </summary>
internal static class Dropdown
{
    static object? _open;
    static string[] _options = Array.Empty<string>();
    static int _chosen, _seen;
    static Action<int>? _pick;
    static Rect _anchor; // the open button, in screen coordinates
    static float _openedAt, _closedAt = float.NegativeInfinity; // the list fades in, and out once closed

    static void Close() { _open = null; _pick = null; _closedAt = Time.unscaledTime; }
    static readonly GUIContent _c = new();

    /// <param name="id">Names this dropdown across frames (compared with Equals).</param>
    /// <param name="chosen">The option shown; -1: none.</param>
    public static void Draw(MenuStyles s, object id, string[] options, int chosen, Action<int> pick)
    {
        // As wide as the widest option, so the button keeps its size whichever is chosen.
        float w = 0;
        foreach (var o in options) { _c.text = o; w = Mathf.Max(w, s.Select.CalcSize(_c).x); }
        _c.text = chosen >= 0 && chosen < options.Length ? options[chosen] : "—";
        var r = GUILayoutUtility.GetRect(_c, s.Select, GUILayout.Width(Mathf.Ceil(w)));
        var open = _open != null && _open.Equals(id);
        Cursors.Hover(r, CursorKind.Hand);
        if (GUI.Button(r, _c, s.Select))
        {
            if (open) { Close(); return; }
            _open = id; open = true; _openedAt = Time.unscaledTime;
        }
        if (Event.current.type == EventType.Repaint) GUI.Label(new Rect(r.xMax - s.Px(26), r.y, s.Px(16), r.height), "▾", s.Fold);
        if (!open) return;
        _options = options; _chosen = chosen; _pick = pick;
        if (Event.current.type != EventType.Layout) _anchor = new Rect(GUIUtility.GUIToScreenPoint(r.position), r.size);
        if (Event.current.type == EventType.Repaint) _seen = Time.frameCount;
    }

    static Rect List(MenuStyles s)
    {
        float pad = s.Px(4), h = _options.Length * s.ControlH + 2 * pad;
        float y = _anchor.yMax + s.Px(4);
        if (y + h > Screen.height) y = Mathf.Max(0, _anchor.y - s.Px(4) - h); // no room under it: above
        return new Rect(_anchor.x, y, _anchor.width, h);
    }

    static int Row(MenuStyles s, Rect list, Vector2 p) => list.Contains(p) ? Mathf.FloorToInt((p.y - list.y - s.Px(4)) / s.ControlH) : -1;

    /// <summary>At the top of OnGUI, before anything else takes the event.</summary>
    public static void Input(MenuStyles s, Event e)
    {
        if (_open == null) return;
        switch (e.type)
        {
            case EventType.MouseDown:
                var i = Row(s, List(s), e.mousePosition);
                var pick = _pick;
                Close();
                if (i >= 0 && i < _options.Length && i != _chosen) pick?.Invoke(i);
                e.Use();
                break;
            case EventType.KeyDown when e.keyCode == KeyCode.Escape:
                Close(); e.Use();
                break;
            case EventType.ScrollWheel:
                Close();
                break;
        }
    }

    /// <summary>At the end of OnGUI's Repaint, over everything. <paramref name="seconds"/>: the fade's length (0: none).</summary>
    public static void Paint(MenuStyles s, float seconds)
    {
        float alpha, dy = 0;
        if (_open != null)
        {
            if (_seen != Time.frameCount) { _open = null; _pick = null; return; } // its button wasn't drawn: the page or menu went
            // In from a few pixels above, as if dropping out of its button.
            (alpha, dy) = ModPage.Motion(Time.unscaledTime - _openedAt, seconds, -1, s.Px(6));
        }
        else
        {
            alpha = 1f - ModPage.Motion(Time.unscaledTime - _closedAt, seconds, 1, 0).Alpha;
            if (alpha <= 0) return;
        }
        var list = List(s);
        list.y += Mathf.Round(dy);
        var keep = GUI.color;
        GUI.color = new Color(keep.r, keep.g, keep.b, keep.a * alpha);
        try { DrawList(s, list, _open != null ? Row(s, list, Event.current.mousePosition) : -1); }
        finally { GUI.color = keep; }
    }

    static void DrawList(MenuStyles s, Rect list, int hover)
    {
        s.Card.Draw(list, false, false, false, false);
        float pad = s.Px(4);
        for (int i = 0; i < _options.Length; i++)
        {
            _c.text = _options[i];
            var row = new Rect(list.x + pad, list.y + pad + i * s.ControlH, list.width - 2 * pad, s.ControlH);
            (i == _chosen ? s.OptionOn : s.Option).Draw(row, _c, i == hover, false, false, false);
        }
    }
}
