using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Celestine;
using MelonLoader.Preferences;
using UnityEngine;

namespace MelonLoader;

/// <summary>Shows an ML mod's preference entries as Celestine setting fields.</summary>
static class PreferenceFields
{
    /// <summary>One field per supported, non-hidden entry of the visible categories <paramref name="owner"/> created.</summary>
    public static List<SettingField> Of(Assembly owner)
    {
        var list = new List<SettingField>();
        foreach (var c in MelonPreferences.Categories.ToArray())
        {
            if (c.Owner != owner || c.IsHidden) continue;
            foreach (var e in c.Entries.ToArray())
                if (!e.IsHidden && For(e) is { } f) list.Add(f);
        }
        return list;
    }

    internal static int Count(Assembly owner)
    {
        var n = 0;
        foreach (var c in MelonPreferences.Categories) if (c.Owner == owner) n += c.Entries.Count;
        return n;
    }

    static SettingField? For(MelonPreferences_Entry e)
    {
        var t = e.GetReflectedType();
        var name = e.Category.Identifier + "." + e.Identifier;
        Func<object?> get = () => e.BoxedValue;
        Action<object?> set = v => e.BoxedValue = v;
        SettingField Make(SettingKind kind, Func<object?>? g = null, Action<object?>? s = null, float min = 0, float max = 0, float step = 0)
            => new(name, e.DisplayName, kind, t, g ?? get, s ?? set, min, max, step);

        if (t == typeof(bool)) return Make(SettingKind.Toggle);
        if (t == typeof(int) || t == typeof(float) || t == typeof(double))
        {
            if (e.Validator is IValueRange r)
                return Make(SettingKind.Slider, s: v => e.BoxedValue = Convert.ChangeType(v, t, CultureInfo.InvariantCulture),
                    min: Convert.ToSingle(r.MinValue, CultureInfo.InvariantCulture), max: Convert.ToSingle(r.MaxValue, CultureInfo.InvariantCulture),
                    step: t == typeof(int) ? 1 : 0);
            return Make(SettingKind.Text, g: () => Convert.ToString(e.BoxedValue, CultureInfo.InvariantCulture), s: v =>
            {
                try { e.BoxedValue = Convert.ChangeType(v, t, CultureInfo.InvariantCulture); }
                catch (Exception x) when (x is FormatException or OverflowException or InvalidCastException) { } // a bad parse leaves the value
            });
        }
        if (t == typeof(string)) return Make(SettingKind.Text);
        if (t == typeof(KeyCode)) return Make(SettingKind.Keybind);
        if (t.IsEnum) return Make(SettingKind.Dropdown);
        if (t == typeof(Color)) return Make(SettingKind.Color);
        return null;
    }
}
