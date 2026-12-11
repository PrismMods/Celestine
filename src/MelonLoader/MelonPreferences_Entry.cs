using System;
using System.Collections.Generic;
using MelonLoader.Preferences;

namespace MelonLoader;

public abstract class MelonPreferences_Entry
{
    protected MelonPreferences_Entry() { }

    public string Identifier { get; internal set; } = "";
    public string DisplayName { get; set; } = "";
    public string? Description { get; set; }
    public bool IsHidden { get; set; }
    public bool DontSaveDefault { get; set; }
    public MelonPreferences_Category Category { get; internal set; } = null!;
    public ValueValidator? Validator { get; internal set; }
    public abstract object? BoxedValue { get; set; }
    public abstract Type GetReflectedType();
    internal abstract bool IsDefault();
}

public class MelonPreferences_Entry<T> : MelonPreferences_Entry
{
    public readonly MelonEvent<T, T> OnEntryValueChanged = new();
    T _value = default!;

    public T DefaultValue { get; set; } = default!;

    /// <summary>Setting a different value (made valid by the validator, if any) fires <see cref="OnEntryValueChanged"/> with old and new.</summary>
    public T Value
    {
        get => _value;
        set
        {
            if (Validator != null) value = (T)Validator.EnsureValid(value!);
            if (EqualityComparer<T>.Default.Equals(_value, value)) return;
            var old = _value;
            _value = value;
            MelonPreferences.Dirty = true;
            OnEntryValueChanged.Invoke(old, value);
        }
    }

    public override object? BoxedValue
    {
        get => Value;
        set => Value = (T)value!;
    }

    public override Type GetReflectedType() => typeof(T);
    internal override bool IsDefault() => EqualityComparer<T>.Default.Equals(_value, DefaultValue);
}
