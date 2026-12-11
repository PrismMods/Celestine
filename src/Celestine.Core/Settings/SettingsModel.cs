using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;

namespace Celestine;

public enum SettingKind { Toggle, Slider, Keybind, Dropdown, Text, Color }

/// <summary>One attributed member of a settings class, with its UI metadata.</summary>
public sealed class SettingField
{
    public string Name { get; }
    public string Label { get; }
    public string? Tooltip { get; }
    public SettingKind Kind { get; }
    public Type ValueType { get; }
    public float Min { get; }
    public float Max { get; }
    public float Step { get; }
    public int MaxLength { get; }
    /// <summary>Enum names for a Dropdown; empty otherwise.</summary>
    public IReadOnlyList<string> Options { get; }
    readonly MemberInfo? _member;
    readonly Func<object?>? _get;
    readonly Action<object?>? _set;

    /// <summary>A field backed by accessors rather than a member (ML preferences); <see cref="Get"/> and <see cref="Set"/> then ignore their target.</summary>
    public SettingField(string name, string label, SettingKind kind, Type type, Func<object?> get, Action<object?> set, float min = 0, float max = 0, float step = 0)
    {
        Name = name; Label = label; Kind = kind; ValueType = type;
        Min = min; Max = max; Step = step;
        // Text has no limit of its own here, but Normalize cuts to MaxLength.
        MaxLength = kind == SettingKind.Text ? 4096 : 0;
        Options = kind == SettingKind.Dropdown ? Enum.GetNames(type) : Array.Empty<string>();
        _get = get; _set = set;
    }

    internal SettingField(MemberInfo member, SettingAttribute a, Type valueType)
    {
        _member = member;
        Name = member.Name;
        Label = a.Label;
        Tooltip = a.Tooltip;
        ValueType = valueType;
        Options = Array.Empty<string>();
        Max = 0; Min = 0; Step = 0; MaxLength = 0;
        switch (a)
        {
            case ToggleAttribute: Kind = SettingKind.Toggle; break;
            case SliderAttribute s: Kind = SettingKind.Slider; Min = s.Min; Max = s.Max; Step = s.Step; break;
            case KeybindAttribute: Kind = SettingKind.Keybind; break;
            case DropdownAttribute: Kind = SettingKind.Dropdown; Options = Enum.GetNames(valueType); break;
            case TextAttribute t: Kind = SettingKind.Text; MaxLength = t.MaxLength; break;
            case ColorAttribute: Kind = SettingKind.Color; break;
            default: throw new ArgumentException("unknown setting attribute " + a.GetType().Name);
        }
    }

    public object? Get(object target) => _get != null ? _get() : _member is FieldInfo f ? f.GetValue(target) : ((PropertyInfo)_member!).GetValue(target);

    /// <summary>Sets the member after <see cref="Normalize"/>, so UI controls can pass what they produce (e.g. a float for an int slider).</summary>
    public void Set(object target, object? value)
    {
        value = Normalize(value);
        if (_set != null) _set(value);
        else if (_member is FieldInfo f) f.SetValue(target, value);
        else ((PropertyInfo)_member!).SetValue(target, value);
    }

    /// <summary>Coerces a raw value to this field's type and limits (clamp, snap, truncate). Throws ArgumentException if it cannot.</summary>
    public object Normalize(object? value)
    {
        try
        {
            switch (Kind)
            {
                case SettingKind.Toggle when value is bool: return value;
                case SettingKind.Color when value is UnityEngine.Color: return value;
                case SettingKind.Text when value is string s: return s.Length > MaxLength ? s.Substring(0, MaxLength) : s;
                case SettingKind.Slider when value is IConvertible and not string and not bool:
                    var d = Math.Min(Math.Max(Convert.ToDouble(value, CultureInfo.InvariantCulture), Min), Max);
                    if (Step > 0) d = Math.Min(Math.Max(Min + Math.Round((d - Min) / Step, MidpointRounding.AwayFromZero) * Step, Min), Max);
                    return ValueType == typeof(int) ? (object)(int)Math.Round(d) : (float)d;
                case SettingKind.Keybind or SettingKind.Dropdown:
                    if (value != null && value.GetType() == ValueType) return value;
                    if (value is string name)
                    {
                        if (!Enum.IsDefined(ValueType, name)) throw new ArgumentException($"unknown value '{name}'");
                        return Enum.Parse(ValueType, name);
                    }
                    if (Kind == SettingKind.Dropdown && value is int i)
                    {
                        if (i < 0 || i >= Options.Count) throw new ArgumentException($"index {i} is out of range");
                        return Enum.Parse(ValueType, Options[i]);
                    }
                    break;
            }
        }
        catch (OverflowException e) { throw new ArgumentException($"setting '{Name}': {e.Message}", e); }
        throw new ArgumentException($"setting '{Name}' ({Kind}) cannot take {(value == null ? "null" : value.GetType().Name)}");
    }
}

public static class SettingsModel
{
    static readonly Dictionary<Type, IReadOnlyList<SettingField>> Cache = new();

    /// <summary>Public instance fields and get+set properties carrying a setting attribute, in declaration order.</summary>
    public static IReadOnlyList<SettingField> Of(Type t)
    {
        lock (Cache)
        {
            if (Cache.TryGetValue(t, out var c)) return c;
            const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
            var list = new List<(int Token, SettingField F)>();
            foreach (var f in t.GetFields(flags))
            {
                if (f.IsInitOnly || f.GetCustomAttribute<SettingAttribute>() is not { } a) continue;
                list.Add((f.MetadataToken, new SettingField(f, a, f.FieldType)));
            }
            foreach (var p in t.GetProperties(flags))
            {
                if (!p.CanRead || !p.CanWrite || p.GetIndexParameters().Length > 0 || p.GetCustomAttribute<SettingAttribute>() is not { } a) continue;
                // Field and property tokens come from different tables, so an auto-property sorts by its backing field.
                var bf = p.DeclaringType!.GetField($"<{p.Name}>k__BackingField", BindingFlags.NonPublic | BindingFlags.Instance);
                list.Add((bf?.MetadataToken ?? int.MaxValue - 100000 + (p.MetadataToken & 0xFFFFFF), new SettingField(p, a, p.PropertyType)));
            }
            // ponytail: hand-written properties (no backing field) sort after all fields; inherited members follow base-then-derived only by token, fine for plain classes.
            return Cache[t] = list.OrderBy(x => x.Token).Select(x => x.F).ToArray();
        }
    }
}
