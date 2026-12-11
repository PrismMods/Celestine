using System;

namespace MelonLoader.Preferences;

public interface IValueRange
{
    object MinValue { get; }
    object MaxValue { get; }
}

/// <summary>Keeps a value between two bounds: out-of-range values are clamped.</summary>
public class ValueRange<T> : ValueValidator, IValueRange where T : IComparable
{
    public T MinValue { get; }
    public T MaxValue { get; }
    object IValueRange.MinValue => MinValue;
    object IValueRange.MaxValue => MaxValue;

    public ValueRange(T minValue, T maxValue)
    {
        if (minValue.CompareTo(maxValue) > 0) throw new ArgumentException($"minValue ({minValue}) is greater than maxValue ({maxValue})");
        MinValue = minValue;
        MaxValue = maxValue;
    }

    public override bool IsValid(object value) => value is T t && t.CompareTo(MinValue) >= 0 && t.CompareTo(MaxValue) <= 0;

    public override object EnsureValid(object value)
    {
        var t = (T)value;
        return t.CompareTo(MinValue) < 0 ? MinValue : t.CompareTo(MaxValue) > 0 ? MaxValue : t;
    }
}
