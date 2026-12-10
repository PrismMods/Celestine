using System;

namespace Celestine;

/// <summary>Base of the six setting attributes. Put one on a public instance field or property of the settings class.</summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public abstract class SettingAttribute : Attribute
{
    public string Label { get; }
    public string? Tooltip { get; set; }
    protected SettingAttribute(string label) { Label = label; }
}

public sealed class ToggleAttribute : SettingAttribute
{
    public ToggleAttribute(string label) : base(label) { }
}

/// <summary>For float and int.</summary>
public sealed class SliderAttribute : SettingAttribute
{
    public float Min { get; }
    public float Max { get; }
    public float Step { get; }
    public SliderAttribute(string label, float min, float max, float step) : base(label) { Min = min; Max = max; Step = step; }
}

/// <summary>For UnityEngine.KeyCode, stored by name.</summary>
public sealed class KeybindAttribute : SettingAttribute
{
    public KeybindAttribute(string label) : base(label) { }
}

/// <summary>For enums, stored by name.</summary>
public sealed class DropdownAttribute : SettingAttribute
{
    public DropdownAttribute(string label) : base(label) { }
}

/// <summary>For string.</summary>
public sealed class TextAttribute : SettingAttribute
{
    public int MaxLength { get; set; } = 256;
    public TextAttribute(string label) : base(label) { }
}

/// <summary>For UnityEngine.Color, stored as #RRGGBBAA.</summary>
public sealed class ColorAttribute : SettingAttribute
{
    public ColorAttribute(string label) : base(label) { }
}
