using System;

namespace MelonLoader;

[AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
public class MelonGameAttribute : Attribute
{
    public MelonGameAttribute(string? developer = null, string? name = null)
    {
        Developer = developer;
        Name = name;
    }

    public string? Developer { get; internal set; }
    public string? Name { get; internal set; }
    public bool Universal => string.IsNullOrEmpty(Developer) || string.IsNullOrEmpty(Name);
}
